using FluentValidation;
using LiftArena.SharedKernel.Authorization;
using LiftArena.SharedKernel.Storage;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.SharedKernel.Web;
using LiftArena.Tenancy.Domain;
using LiftArena.Tenancy.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Tenancy.Features;

/// <param name="UploadUrl">PUT the file here (header "x-ms-blob-type: BlockBlob"); valid for a few minutes.</param>
/// <param name="FileName">Send this to PUT /branding/logo or /branding/hero after the upload.</param>
/// <param name="MaxBytes">Per image: logo and hero have their own limits.</param>
internal sealed record BrandingUploadResponse(
    Uri UploadUrl, string FileName, DateTimeOffset ExpiresAt, IReadOnlyDictionary<string, long> MaxBytes, IReadOnlyList<string> AllowedTypes);

internal sealed record SetBrandingImageRequest(string FileName);

internal sealed class SetBrandingImageValidator : AbstractValidator<SetBrandingImageRequest>
{
    public SetBrandingImageValidator() =>
        RuleFor(r => r.FileName).NotEmpty().WithErrorCode("common.required").MaximumLength(200).WithErrorCode("common.too_long");
}

/// <summary>
/// Logo and hero image (#23), the same two steps as the profile photo (#79): a create-only link into this gym's folder
/// of the staging container; the browser uploads directly; then the API checks the file (in this gym's folder, size,
/// real type from its first bytes: PNG, JPEG or WebP, never SVG, which can carry scripts) and copies those exact bytes
/// to the public branding container under a name it chose. Saving bumps the branding version, so phones re-download
/// the theme. Owner only, like the colors.
/// </summary>
internal static class BrandingImageEndpoints
{
    /// <summary>A logo is small (shown at 40 px high); a hero photo is wide. Apps shrink images before uploading.</summary>
    private static readonly Dictionary<BrandingImage, long> MaxBytes = new()
    {
        [BrandingImage.Logo] = 1024 * 1024,
        [BrandingImage.Hero] = 3 * 1024 * 1024,
    };

    private static readonly string[] AllowedTypes = ["image/png", "image/jpeg", "image/webp"];

    public static void Map(RouteGroupBuilder gym)
    {
        gym.MapPost("/branding/upload-url", CreateUploadUrlAsync).WithName("CreateBrandingUploadUrl").RefuseInDemo().WithTags("Branding")
            .WithSummary("A short-lived link to upload a logo or hero image to").RequirePermission(Permissions.BrandingEdit)
            .RequireRateLimiting(RateLimitPolicies.Uploads);

        // One pair of endpoints per image, from the same handlers: each gets its own route and operationId
        // (SetBrandingLogo, DeleteBrandingHero, ...), so the generated client reads naturally.
        foreach (var image in Enum.GetValues<BrandingImage>())
        {
            var path = $"/branding/{image.ToString().ToLowerInvariant()}";
            gym.MapPut(path, (SetBrandingImageRequest request, ITenantContext tenant, TenancyDbContext db, IFileStorage files, CancellationToken ct) =>
                    SetAsync(image, request, tenant, db, files, ct))
                .WithName($"SetBranding{image}").WithTags("Branding").WithSummary($"Use the uploaded file as the gym's {image.ToString().ToLowerInvariant()}")
                .WithValidation<SetBrandingImageRequest>().RequirePermission(Permissions.BrandingEdit);

            gym.MapDelete(path, (ITenantContext tenant, TenancyDbContext db, IFileStorage files, CancellationToken ct) =>
                    RemoveAsync(image, tenant, db, files, ct))
                .WithName($"DeleteBranding{image}").WithTags("Branding").WithSummary($"Remove the gym's {image.ToString().ToLowerInvariant()}")
                .RequirePermission(Permissions.BrandingEdit);
        }
    }

    private static string UploadFolder(Guid gymId) => $"gyms/{gymId}/";

    private static async Task<Ok<BrandingUploadResponse>> CreateUploadUrlAsync(ITenantContext tenant, IFileStorage files, CancellationToken cancellationToken)
    {
        var fileName = $"{UploadFolder(tenant.GymId!.Value)}{Guid.CreateVersion7()}";
        var link = await files.CreateUploadLinkAsync(FileContainers.Uploads, fileName, TimeSpan.FromMinutes(5), cancellationToken);
        var limits = MaxBytes.ToDictionary(p => p.Key.ToString().ToLowerInvariant(), p => p.Value);
        return TypedResults.Ok(new BrandingUploadResponse(link.Url, fileName, link.ExpiresAt, limits, AllowedTypes));
    }

    private static async Task<Results<Ok<BrandingResponse>, ProblemHttpResult>> SetAsync(
        BrandingImage image, SetBrandingImageRequest request, ITenantContext tenant, TenancyDbContext db, IFileStorage files, CancellationToken cancellationToken)
    {
        var gymId = tenant.GymId!.Value;
        if (!request.FileName.StartsWith(UploadFolder(gymId), StringComparison.Ordinal) || request.FileName.Contains("..", StringComparison.Ordinal))
        {
            return TenancyErrors.ImageInvalid.ToProblem(); // only files from this gym's own upload links
        }

        var limit = MaxBytes[image];
        var stored = await files.GetAsync(FileContainers.Uploads, request.FileName, cancellationToken);
        if (stored is null || stored.Size is 0 || stored.Size > limit)
        {
            if (stored is not null)
            {
                await files.DeleteAsync(FileContainers.Uploads, request.FileName, cancellationToken);
            }

            return (stored is null ? TenancyErrors.ImageInvalid : TenancyErrors.ImageTooLarge).ToProblem();
        }

        // Size checked, so reading it all is cheap; exactly these bytes are judged and published.
        var content = await files.ReadAsync(FileContainers.Uploads, request.FileName, cancellationToken);
        await files.DeleteAsync(FileContainers.Uploads, request.FileName, cancellationToken);
        if (content is not { Length: > 0 } || content.Length > limit || FileSignatures.ImageType(content) is not { } contentType)
        {
            return TenancyErrors.ImageInvalid.ToProblem();
        }

        var published = $"{gymId}/{image.ToString().ToLowerInvariant()}-{Guid.CreateVersion7()}{FileSignatures.Extension(contentType)}";
        await files.WriteAsync(FileContainers.Branding, published, content, contentType, cancellationToken);

        var branding = await db.Brandings.FirstOrDefaultAsync(cancellationToken);
        if (branding is null)
        {
            branding = GymBranding.Default(gymId); // a logo before any colors: keep LiftArena's neutral colors
            db.Brandings.Add(branding);
        }

        var previous = branding.ReplaceImage(image, published);
        await db.SaveChangesAsync(cancellationToken);
        if (previous is not null)
        {
            await files.DeleteAsync(FileContainers.Branding, previous, cancellationToken); // after saving: never a broken link
        }

        return TypedResults.Ok(BrandingResponse.From(branding, files));
    }

    private static async Task<Ok<BrandingResponse>> RemoveAsync(
        BrandingImage image, ITenantContext tenant, TenancyDbContext db, IFileStorage files, CancellationToken cancellationToken)
    {
        var branding = await db.Brandings.FirstOrDefaultAsync(cancellationToken);
        if (branding is null)
        {
            return TypedResults.Ok(BrandingResponse.From(GymBranding.Default(tenant.GymId!.Value), files));
        }

        var previous = branding.ReplaceImage(image, null);
        await db.SaveChangesAsync(cancellationToken);
        if (previous is not null)
        {
            await files.DeleteAsync(FileContainers.Branding, previous, cancellationToken);
        }

        return TypedResults.Ok(BrandingResponse.From(branding, files));
    }
}
