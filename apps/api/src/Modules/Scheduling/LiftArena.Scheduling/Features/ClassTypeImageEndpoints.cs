using FluentValidation;
using LiftArena.Billing.Contracts;
using LiftArena.Scheduling.Domain;
using LiftArena.Scheduling.Persistence;
using LiftArena.SharedKernel.Authorization;
using LiftArena.SharedKernel.Storage;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.SharedKernel.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Scheduling.Features;

/// <param name="UploadUrl">PUT the file here (header "x-ms-blob-type: BlockBlob"); valid for a few minutes.</param>
/// <param name="FileName">Send this to PUT /class-types/{id}/image after the upload.</param>
internal sealed record ClassTypeUploadResponse(Uri UploadUrl, string FileName, DateTimeOffset ExpiresAt, long MaxBytes, IReadOnlyList<string> AllowedTypes);

internal sealed record SetClassTypeImageRequest(string FileName);

internal sealed class SetClassTypeImageValidator : AbstractValidator<SetClassTypeImageRequest>
{
    public SetClassTypeImageValidator() =>
        RuleFor(r => r.FileName).NotEmpty().WithErrorCode("common.required").MaximumLength(200).WithErrorCode("common.too_long");
}

/// <summary>
/// A class type's picture (#120), the same two steps as the gym's logo (#23): a create-only link into this gym's upload
/// folder, the browser uploads directly, then the API checks the real type from the first bytes (PNG, JPEG, WebP; never
/// SVG) and the size, and copies exactly those bytes to the public branding container under a name it chose. Public,
/// because the schedule shows it to members and on the gym page.
/// </summary>
internal static class ClassTypeImageEndpoints
{
    public const long MaxBytes = 2 * 1024 * 1024;

    private static readonly string[] AllowedTypes = ["image/png", "image/jpeg", "image/webp"];

    public static void Map(RouteGroupBuilder gym)
    {
        gym.MapPost("/class-types/upload-url", CreateUploadUrlAsync).WithName("CreateClassTypeUploadUrl").RefuseInDemo().WithTags("Scheduling")
            .WithSummary("A short-lived link to upload a class type's picture to").RequirePermission(Permissions.ScheduleManage)
            .RequireRateLimiting(RateLimitPolicies.Uploads);

        gym.MapPut("/class-types/{id:guid}/image", SetAsync).WithName("SetClassTypeImage").WithTags("Scheduling")
            .WithSummary("Use the uploaded file as the class type's picture").WithValidation<SetClassTypeImageRequest>()
            .RequirePermission(Permissions.ScheduleManage).ProducesProblem(StatusCodes.Status404NotFound);

        gym.MapDelete("/class-types/{id:guid}/image", RemoveAsync).WithName("DeleteClassTypeImage").WithTags("Scheduling")
            .WithSummary("Remove the class type's picture").RequirePermission(Permissions.ScheduleManage)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static string UploadFolder(Guid gymId) => $"gyms/{gymId}/";

    private static async Task<Ok<ClassTypeUploadResponse>> CreateUploadUrlAsync(ITenantContext tenant, IFileStorage files, CancellationToken cancellationToken)
    {
        var fileName = $"{UploadFolder(tenant.GymId!.Value)}{Guid.CreateVersion7()}";
        var link = await files.CreateUploadLinkAsync(FileContainers.Uploads, fileName, TimeSpan.FromMinutes(5), cancellationToken);
        return TypedResults.Ok(new ClassTypeUploadResponse(link.Url, fileName, link.ExpiresAt, MaxBytes, AllowedTypes));
    }

    private static async Task<Results<Ok<ClassTypeResponse>, ProblemHttpResult>> SetAsync(
        Guid id, SetClassTypeImageRequest request, ITenantContext tenant, SchedulingDbContext db, IBillingApi billing, IFileStorage files,
        CancellationToken cancellationToken)
    {
        var gymId = tenant.GymId!.Value;
        if (await db.ClassTypes.FirstOrDefaultAsync(t => t.Id == id, cancellationToken) is not { } type)
        {
            return SchedulingErrors.ClassTypeNotFound.ToProblem();
        }

        if (!request.FileName.StartsWith(UploadFolder(gymId), StringComparison.Ordinal) || request.FileName.Contains("..", StringComparison.Ordinal))
        {
            return SchedulingErrors.ImageInvalid.ToProblem(); // only files from this gym's own upload links
        }

        var stored = await files.GetAsync(FileContainers.Uploads, request.FileName, cancellationToken);
        if (stored is null || stored.Size is 0 || stored.Size > MaxBytes)
        {
            if (stored is not null)
            {
                await files.DeleteAsync(FileContainers.Uploads, request.FileName, cancellationToken);
            }

            return (stored is null ? SchedulingErrors.ImageInvalid : SchedulingErrors.ImageTooLarge).ToProblem();
        }

        // Size checked, so reading it all is cheap; exactly these bytes are judged and published.
        var content = await files.ReadAsync(FileContainers.Uploads, request.FileName, cancellationToken);
        await files.DeleteAsync(FileContainers.Uploads, request.FileName, cancellationToken);
        if (content is not { Length: > 0 } || content.Length > MaxBytes || FileSignatures.ImageType(content) is not { } contentType)
        {
            return SchedulingErrors.ImageInvalid.ToProblem();
        }

        var published = $"{gymId}/class-type-{Guid.CreateVersion7()}{FileSignatures.Extension(contentType)}";
        await files.WriteAsync(FileContainers.Branding, published, content, contentType, cancellationToken);
        var previous = type.ReplaceImage(published);
        await db.SaveChangesAsync(cancellationToken);
        if (previous is not null)
        {
            await files.DeleteAsync(FileContainers.Branding, previous, cancellationToken); // after saving: never a broken link
        }

        return TypedResults.Ok(ClassTypeResponse.From(type, await SpaceEndpoints.ServicesAsync(billing, cancellationToken), files));
    }

    private static async Task<Results<Ok<ClassTypeResponse>, ProblemHttpResult>> RemoveAsync(
        Guid id, SchedulingDbContext db, IBillingApi billing, IFileStorage files, CancellationToken cancellationToken)
    {
        if (await db.ClassTypes.FirstOrDefaultAsync(t => t.Id == id, cancellationToken) is not { } type)
        {
            return SchedulingErrors.ClassTypeNotFound.ToProblem();
        }

        var previous = type.ReplaceImage(null);
        await db.SaveChangesAsync(cancellationToken);
        if (previous is not null)
        {
            await files.DeleteAsync(FileContainers.Branding, previous, cancellationToken);
        }

        return TypedResults.Ok(ClassTypeResponse.From(type, await SpaceEndpoints.ServicesAsync(billing, cancellationToken), files));
    }
}
