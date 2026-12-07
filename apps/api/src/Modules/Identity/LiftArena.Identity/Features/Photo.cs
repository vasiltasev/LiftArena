using FluentValidation;
using LiftArena.Identity.Domain;
using LiftArena.Identity.Persistence;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Storage;
using LiftArena.SharedKernel.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace LiftArena.Identity.Features;

/// <param name="UploadUrl">PUT the file here (header "x-ms-blob-type: BlockBlob"); valid for a few minutes.</param>
/// <param name="FileName">Send this to POST /me/photo after the upload.</param>
internal sealed record PhotoUploadResponse(Uri UploadUrl, string FileName, DateTimeOffset ExpiresAt, long MaxBytes, IReadOnlyList<string> AllowedTypes);

internal sealed record SetPhotoRequest(string FileName);

internal sealed class SetPhotoValidator : AbstractValidator<SetPhotoRequest>
{
    public SetPhotoValidator() => RuleFor(r => r.FileName).NotEmpty().WithErrorCode("common.required").MaximumLength(200).WithErrorCode("common.too_long");
}

/// <summary>
/// Profile photo in two steps, so the bytes never pass through the API: (1) the API hands out a short-lived link that
/// can write one new file in the caller's own folder; the app uploads to Blob Storage directly; (2) the app reports the
/// file, and the API checks it, because a signed link can't limit size or type: it must exist in the caller's folder,
/// be at most 2 MB, and really be a JPEG, PNG or WebP (judged by its first bytes, not the claimed type).
/// Apps shrink photos before uploading (which also drops the GPS location phone photos carry).
/// </summary>
internal static class PhotoEndpoints
{
    public const string Container = "profile-photos";
    public const long MaxBytes = 2 * 1024 * 1024;
    private static readonly string[] AllowedTypes = ["image/jpeg", "image/png", "image/webp"];

    public static void Map(RouteGroupBuilder me)
    {
        me.MapPost("/photo/upload-url", CreateUploadUrlAsync)
            .WithName("CreatePhotoUploadUrl")
            .WithSummary("A short-lived link to upload a new profile photo to")
            .RequireAuthorization();

        me.MapPost("/photo", SetAsync)
            .WithName("SetMyPhoto")
            .WithSummary("Use the uploaded file as my profile photo")
            .WithValidation<SetPhotoRequest>()
            .RequireAuthorization();

        me.MapDelete("/photo", RemoveAsync)
            .WithName("DeleteMyPhoto")
            .WithSummary("Remove my profile photo")
            .RequireAuthorization();
    }

    private static async Task<Ok<PhotoUploadResponse>> CreateUploadUrlAsync(
        ICurrentUser currentUser, IFileStorage files, CancellationToken cancellationToken)
    {
        var fileName = $"{currentUser.UserId}/{Guid.CreateVersion7()}";
        var link = await files.CreateUploadLinkAsync(Container, fileName, TimeSpan.FromMinutes(5), cancellationToken);
        return TypedResults.Ok(new PhotoUploadResponse(link.Url, fileName, link.ExpiresAt, MaxBytes, AllowedTypes));
    }

    private static async Task<Results<Ok<MeResponse>, ProblemHttpResult>> SetAsync(
        SetPhotoRequest request, ICurrentUser currentUser, IdentityModuleDbContext db, IFileStorage files, CancellationToken cancellationToken)
    {
        if (!request.FileName.StartsWith($"{currentUser.UserId}/", StringComparison.Ordinal) || request.FileName.Contains("..", StringComparison.Ordinal))
        {
            return IdentityErrors.PhotoInvalid.ToProblem(); // only files from the caller's own upload links
        }

        var stored = await files.GetAsync(Container, request.FileName, cancellationToken);
        if (stored is null || stored.Size is 0 or > MaxBytes)
        {
            await DeleteQuietlyAsync(files, stored, request.FileName, cancellationToken);
            return IdentityErrors.PhotoInvalid.ToProblem();
        }

        var start = await files.ReadStartAsync(Container, request.FileName, FileSignatures.BytesNeeded, cancellationToken);
        if (FileSignatures.ImageType(start) is null)
        {
            await files.DeleteAsync(Container, request.FileName, cancellationToken);
            return IdentityErrors.PhotoInvalid.ToProblem();
        }

        var user = await MeEndpoints.CurrentAsync(db, currentUser, cancellationToken);
        var previous = user.ReplacePhoto(request.FileName);
        await db.SaveChangesAsync(cancellationToken);
        if (previous is not null && previous != request.FileName)
        {
            await files.DeleteAsync(Container, previous, cancellationToken);
        }

        return TypedResults.Ok(await MeEndpoints.ToResponseAsync(user, files, cancellationToken));
    }

    private static async Task<NoContent> RemoveAsync(
        ICurrentUser currentUser, IdentityModuleDbContext db, IFileStorage files, CancellationToken cancellationToken)
    {
        var user = await MeEndpoints.CurrentAsync(db, currentUser, cancellationToken);
        var previous = user.ReplacePhoto(null);
        await db.SaveChangesAsync(cancellationToken);
        if (previous is not null)
        {
            await files.DeleteAsync(Container, previous, cancellationToken);
        }

        return TypedResults.NoContent();
    }

    private static Task DeleteQuietlyAsync(IFileStorage files, StoredFile? stored, string fileName, CancellationToken cancellationToken) =>
        stored is null ? Task.CompletedTask : files.DeleteAsync(Container, fileName, cancellationToken);
}
