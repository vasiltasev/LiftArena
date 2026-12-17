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

namespace LiftArena.Tenancy.Features;

/// <summary>PATCH: only the fields sent change; an empty tagline removes it. The slug can't be changed.</summary>
internal sealed record UpdateGymRequest(string? Name, string? Tagline, string? DefaultTimeZone, string? DefaultLanguage);

internal sealed class UpdateGymValidator : AbstractValidator<UpdateGymRequest>
{
    public UpdateGymValidator()
    {
        RuleFor(r => r.Name).Must(n => !string.IsNullOrWhiteSpace(n)).WithErrorCode("common.required")
            .MaximumLength(100).WithErrorCode("common.too_long").When(r => r.Name is not null);
        RuleFor(r => r.Tagline).MaximumLength(200).WithErrorCode("common.too_long");
        RuleFor(r => r.DefaultTimeZone).Must(LocationRules.IsIanaTimeZone).WithErrorCode(TenancyErrors.TimeZoneInvalid).When(r => r.DefaultTimeZone is not null);
        RuleFor(r => r.DefaultLanguage).Must(l => Gym.Languages.Contains(l!)).WithErrorCode(TenancyErrors.LanguageInvalid)
            .When(r => r.DefaultLanguage is not null);
    }
}

/// <summary>The gym's own details (wizard step 1 when coming back, Settings → General). Staff read, the Owner edits.</summary>
internal static class GymDetailsEndpoints
{
    public static void Map(RouteGroupBuilder gym)
    {
        gym.MapGet("/", GetAsync).WithName("GetGym").WithSummary("This gym's details").WithTags("Gym")
            .RequirePermission(Permissions.GymRead);

        gym.MapPatch("/", UpdateAsync).WithName("UpdateGym").WithSummary("Change name, tagline, time zone or language (send only what changes)")
            .WithTags("Gym").WithValidation<UpdateGymRequest>().RequirePermission(Permissions.GymEdit);
    }

    private static async Task<Ok<GymResponse>> GetAsync(ITenantContext tenant, TenancyDbContext db, CancellationToken cancellationToken)
    {
        var gym = await db.Gyms.AsNoTracking().SingleAsync(g => g.Id == tenant.GymId, cancellationToken);
        return TypedResults.Ok(GymResponse.From(gym));
    }

    private static object Snapshot(Gym gym) =>
        new { name = gym.Name, tagline = gym.Tagline, timeZone = gym.DefaultTimeZone, language = gym.DefaultLanguage };

    private static async Task<Ok<GymResponse>> UpdateAsync(
        UpdateGymRequest request, ITenantContext tenant, TenancyDbContext db, IAuditLog audit, CancellationToken cancellationToken)
    {
        var gym = await db.Gyms.SingleAsync(g => g.Id == tenant.GymId, cancellationToken);
        var before = Snapshot(gym);
        gym.ChangeDetails(request.Name, request.Tagline, request.DefaultTimeZone, request.DefaultLanguage);
        audit.Record(db, new AuditRecord(AuditActions.GymDetailsChanged, nameof(Gym), gym.Id, Before: before, After: Snapshot(gym)));
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(GymResponse.From(gym));
    }
}
