using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Domain;
using LiftArena.Tenancy.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Tenancy.Features.Staff;

/// <summary>
/// Who may do what to whom on the staff (#26, decided with the owner). The permission filter already let the caller in
/// (Staff.Invite / Staff.Remove for Managers too); these are the finer rules that depend on the target:
/// a Manager handles only FrontDesk / Trainer / Specialist, only at their own locations, and never themselves.
/// </summary>
internal static class StaffRules
{
    public static readonly IReadOnlySet<GymRole> ManagerMayHandle = new HashSet<GymRole> { GymRole.FrontDesk, GymRole.Trainer, GymRole.Specialist };

    public static bool IsOwner(ITenantContext tenant) => tenant.Roles.Contains(GymRole.Owner);

    /// <summary>A Manager may invite this role to these locations (Owners may invite anyone anywhere).</summary>
    public static bool MayInvite(ITenantContext tenant, GymRole role, IReadOnlyCollection<Guid> locationIds) =>
        IsOwner(tenant) || (ManagerMayHandle.Contains(role) && locationIds.All(tenant.LocationIds.Contains));

    /// <summary>A Manager may remove a FrontDesk / Trainer / Specialist who works only at the Manager's locations.</summary>
    public static bool MayRemove(ITenantContext tenant, GymUser target) =>
        IsOwner(tenant)
        || (target.Id != tenant.GymUserId
            && target.Roles.All(r => r.Role == GymRole.Member || ManagerMayHandle.Contains(r.Role))
            && target.Locations.All(l => tenant.LocationIds.Contains(l.LocationId)));

    /// <summary>Active locations of this gym among the given IDs (the query filter keeps other gyms' out).</summary>
    public static async Task<bool> AreActiveLocationsAsync(TenancyDbContext db, IReadOnlyCollection<Guid> locationIds, CancellationToken cancellationToken)
    {
        var distinct = locationIds.Distinct().ToList();
        var found = await db.Locations.CountAsync(l => distinct.Contains(l.Id) && l.IsActive, cancellationToken);
        return found == distinct.Count;
    }

    /// <summary>Active Owners at this gym, without <paramref name="except"/> (to check "would the gym lose its last owner?").</summary>
    public static Task<int> OtherActiveOwnersAsync(TenancyDbContext db, Guid except, CancellationToken cancellationToken) =>
        db.GymUsers.CountAsync(
            g => g.Id != except && g.Status == GymUserStatus.Active && g.Roles.Any(r => r.Role == GymRole.Owner), cancellationToken);
}
