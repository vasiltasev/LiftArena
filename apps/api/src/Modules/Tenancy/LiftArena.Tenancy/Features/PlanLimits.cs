using LiftArena.Billing.Contracts;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Domain;
using LiftArena.Tenancy.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Tenancy.Features;

/// <summary>
/// The LiftArena plan's limits, checked when something is added (#38, finishes #24): opening a location and a new member
/// joining. Nothing already there is ever taken away; the gym is only stopped from growing past its plan, with a 409
/// whose code the apps turn into "upgrade your plan".
/// </summary>
internal static class PlanLimits
{
    public static Task<int> ActiveMembersAsync(TenancyDbContext db, CancellationToken cancellationToken) =>
        db.GymUsers.CountAsync(g => g.Status == GymUserStatus.Active && g.Roles.Any(r => r.Role == GymRole.Member), cancellationToken);

    /// <summary>One more open location within the plan? (Call with the gym selected.)</summary>
    public static async Task<Error?> CheckLocationAsync(TenancyDbContext db, IBillingApi billing, Guid gymId, CancellationToken cancellationToken)
    {
        var limits = await billing.GetPlatformLimitsAsync(gymId, cancellationToken);
        return limits.MaxLocations is { } max && await db.Locations.CountAsync(l => l.IsActive, cancellationToken) >= max
            ? TenancyErrors.PlanLimitLocations
            : null;
    }

    /// <summary>One more active member within the plan? (Call with the gym selected.)</summary>
    public static async Task<Error?> CheckMemberAsync(TenancyDbContext db, IBillingApi billing, Guid gymId, CancellationToken cancellationToken)
    {
        var limits = await billing.GetPlatformLimitsAsync(gymId, cancellationToken);
        return limits.MaxActiveMembers is { } max && await ActiveMembersAsync(db, cancellationToken) >= max
            ? TenancyErrors.PlanLimitMembers
            : null;
    }
}
