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
using Npgsql;

namespace LiftArena.Tenancy.Features;

/// <param name="Version">Changes on every save (images too). Phones compare it before downloading the theme again.</param>
/// <param name="LogoUrl">Permanent public address, or null: show the gym's name instead.</param>
internal sealed record BrandingResponse(
    string PrimaryColor, string SecondaryColor, string AccentColor, string FontFamily, Uri? LogoUrl, Uri? HeroImageUrl, uint Version)
{
    public static BrandingResponse From(GymBranding b, IFileStorage files) => new(
        b.PrimaryColor, b.SecondaryColor, b.AccentColor, b.FontFamily,
        b.LogoBlob is null ? null : files.PublicUrl(FileContainers.Branding, b.LogoBlob),
        b.HeroBlob is null ? null : files.PublicUrl(FileContainers.Branding, b.HeroBlob),
        b.Version);
}

internal sealed record UpdateBrandingRequest(string PrimaryColor, string SecondaryColor, string AccentColor, string FontFamily);

internal sealed class UpdateBrandingValidator : AbstractValidator<UpdateBrandingRequest>
{
    public UpdateBrandingValidator()
    {
        RuleFor(r => r.PrimaryColor).Must(GymBranding.IsHexColor).WithErrorCode(TenancyErrors.ColorInvalid);
        RuleFor(r => r.SecondaryColor).Must(GymBranding.IsHexColor).WithErrorCode(TenancyErrors.ColorInvalid);
        RuleFor(r => r.AccentColor).Must(GymBranding.IsHexColor).WithErrorCode(TenancyErrors.ColorInvalid);
        RuleFor(r => r.FontFamily).Must(f => GymBranding.FontPresets.Contains(f)).WithErrorCode(TenancyErrors.FontInvalid);
    }
}

/// <summary>
/// The gym's colors and heading font (#23). GET for all staff (the dashboard themes itself with it), PUT for the Owner,
/// with ETag / If-Match so two people editing at once can't overwrite each other. Gyms that never saved get LiftArena's
/// neutral brand (version 0). Contrast is not enforced here: DESIGN.md says warn and still allow saving, because the
/// apps compute readable text colors anyway; the warning is the Branding page's job.
/// </summary>
internal static class BrandingEndpoints
{
    public static void Map(RouteGroupBuilder gym)
    {
        gym.MapGet("/branding", GetAsync).WithName("GetBranding").WithSummary("The gym's colors and heading font (ETag)")
            .WithTags("Branding").RequirePermission(Permissions.GymRead);

        gym.MapPut("/branding", UpdateAsync).WithName("UpdateBranding").WithSummary("Change colors and heading font (If-Match required)")
            .WithTags("Branding").WithValidation<UpdateBrandingRequest>().RequirePermission(Permissions.BrandingEdit)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed).ProducesProblem(StatusCodes.Status428PreconditionRequired);
    }

    private static async Task<Ok<BrandingResponse>> GetAsync(
        ITenantContext tenant, TenancyDbContext db, IFileStorage files, HttpResponse response, CancellationToken cancellationToken)
    {
        var branding = await db.Brandings.AsNoTracking().FirstOrDefaultAsync(cancellationToken) ?? GymBranding.Default(tenant.GymId!.Value);
        ETags.Set(response, branding.Version);
        return TypedResults.Ok(BrandingResponse.From(branding, files));
    }

    private static async Task<Results<Ok<BrandingResponse>, ProblemHttpResult>> UpdateAsync(
        UpdateBrandingRequest request, ITenantContext tenant, TenancyDbContext db, IFileStorage files, HttpRequest http, CancellationToken cancellationToken)
    {
        if (!ETags.TryReadIfMatch(http, out var expected))
        {
            return ETags.Missing.ToProblem();
        }

        var branding = await db.Brandings.FirstOrDefaultAsync(cancellationToken);
        if (branding is null)
        {
            if (expected != 0)
            {
                return ETags.Stale.ToProblem(); // the client saw a saved version, but there is none: something is off
            }

            branding = GymBranding.Create(tenant.GymId!.Value, request.PrimaryColor, request.SecondaryColor, request.AccentColor, request.FontFamily);
            db.Brandings.Add(branding);
        }
        else
        {
            if (branding.Version != expected)
            {
                return ETags.Stale.ToProblem();
            }

            // Also guards the moment between this read and the save: EF sends "WHERE xmin = expected".
            db.Entry(branding).Property(b => b.Version).OriginalValue = expected;
            branding.Change(request.PrimaryColor, request.SecondaryColor, request.AccentColor, request.FontFamily);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException) // someone saved in between (xmin changed)
        {
            return ETags.Stale.ToProblem();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return ETags.Stale.ToProblem(); // two first saves of the same gym at once: the other one won
        }

        http.HttpContext.Response.Headers.ETag = ETags.Format(branding.Version);
        return TypedResults.Ok(BrandingResponse.From(branding, files));
    }
}
