using FluentValidation;
using LiftArena.SharedKernel.Auditing;
using LiftArena.SharedKernel.Authorization;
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

/// <param name="Version">Also sent as the ETag; in the body too, so clients that can't read headers can send If-Match.</param>
internal sealed record GymSettingsResponse(GymSettingsValues Settings, uint Version)
{
    public static GymSettingsResponse From(GymSettings s) => new(s.ToValues(), s.Version);
}

internal sealed class GymSettingsValidator : AbstractValidator<GymSettingsValues>
{
    public GymSettingsValidator()
    {
        // Generous ranges: they stop typos (a grace period of 3000 days), not choices a real gym might make.
        Range(v => v.PaymentGracePeriodDays, 0, 60);
        Range(v => v.BookingOpensDaysBefore, 1, 90);
        Range(v => v.BookingClosesMinutesBefore, 0, 24 * 60);
        Range(v => v.CancellationCutoffHours, 0, 7 * 24);
        Range(v => v.WaitlistPromotionCutoffHours, 0, 7 * 24);
        Range(v => v.AppointmentApprovalTimeoutHours, 1, 7 * 24);
        Range(v => v.MinGroupDecisionHours, 0, 7 * 24);
        Range(v => v.NoShowLimit, 1, 100);
        Range(v => v.NoShowWindowDays, 1, 365);
        Range(v => v.NoShowBlockDays, 0, 365);
        Range(v => v.AutoCheckoutMinutes, 15, 24 * 60);
        Range(v => v.LateToleranceMinutes, 0, 240);
    }

    private void Range(System.Linq.Expressions.Expression<Func<GymSettingsValues, int>> property, int min, int max) =>
        RuleFor(property).InclusiveBetween(min, max).WithErrorCode(TenancyErrors.SettingInvalid);
}

/// <summary>
/// The gym's rules (GymSettings) as one form: GET and PUT the whole set, with ETag / If-Match like branding, so two
/// managers editing at once can't overwrite each other. Gyms created before #22 have no row yet and read the defaults.
/// </summary>
internal static class SettingsEndpoints
{
    public static void Map(RouteGroupBuilder gym)
    {
        gym.MapGet("/settings", GetAsync).WithName("GetGymSettings").WithSummary("All gym rules (ETag)").WithTags("Settings")
            .RequirePermission(Permissions.SettingsManage);

        gym.MapPut("/settings", UpdateAsync).WithName("UpdateGymSettings").WithSummary("Replace all gym rules (If-Match required)")
            .WithTags("Settings").WithValidation<GymSettingsValues>().RequirePermission(Permissions.SettingsManage)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed).ProducesProblem(StatusCodes.Status428PreconditionRequired);
    }

    private static async Task<Ok<GymSettingsResponse>> GetAsync(ITenantContext tenant, TenancyDbContext db, HttpResponse response, CancellationToken cancellationToken)
    {
        var settings = await db.Settings.AsNoTracking().FirstOrDefaultAsync(cancellationToken) ?? GymSettings.Defaults(tenant.GymId!.Value);
        ETags.Set(response, settings.Version);
        return TypedResults.Ok(GymSettingsResponse.From(settings));
    }

    private static async Task<Results<Ok<GymSettingsResponse>, ProblemHttpResult>> UpdateAsync(
        GymSettingsValues request, ITenantContext tenant, TenancyDbContext db, HttpRequest http, IAuditLog audit, CancellationToken cancellationToken)
    {
        if (!ETags.TryReadIfMatch(http, out var expected))
        {
            return ETags.Missing.ToProblem();
        }

        var settings = await db.Settings.FirstOrDefaultAsync(cancellationToken);
        if (settings is null)
        {
            if (expected != 0)
            {
                return ETags.Stale.ToProblem();
            }

            settings = GymSettings.Defaults(tenant.GymId!.Value);
            db.Settings.Add(settings);
        }
        else
        {
            if (settings.Version != expected)
            {
                return ETags.Stale.ToProblem();
            }

            db.Entry(settings).Property(s => s.Version).OriginalValue = expected;
        }

        var before = settings.ToValues(); // a gym without saved settings starts from the defaults
        settings.Change(request);
        audit.Record(db, new AuditRecord(AuditActions.GymSettingsChanged, nameof(GymSettings), settings.GymId, Before: before, After: settings.ToValues()));

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ETags.Stale.ToProblem();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return ETags.Stale.ToProblem();
        }

        ETags.Set(http.HttpContext.Response, settings.Version);
        return TypedResults.Ok(GymSettingsResponse.From(settings));
    }
}
