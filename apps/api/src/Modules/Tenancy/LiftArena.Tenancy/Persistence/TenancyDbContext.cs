using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Domain;
using LiftArena.Tenancy.Features.TenantResolution;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Tenancy.Persistence;

/// <summary>Tenancy's own DbContext and schema. Other modules never use it; they ask <c>ITenancyApi</c>.</summary>
internal sealed class TenancyDbContext(DbContextOptions<TenancyDbContext> options, ITenantContext tenant, TenantAccessCache accessCache)
    : ModuleDbContext(options, tenant)
{
    public const string SchemaName = "tenancy";

    public DbSet<Gym> Gyms => Set<Gym>();

    public DbSet<GymUser> GymUsers => Set<GymUser>();

    public DbSet<Location> Locations => Set<Location>();

    public DbSet<GymBranding> Brandings => Set<GymBranding>();

    public DbSet<GymSettings> Settings => Set<GymSettings>();

    public DbSet<StaffInvitation> StaffInvitations => Set<StaffInvitation>();

    public DbSet<StaffProfile> StaffProfiles => Set<StaffProfile>();

    protected override string Schema => SchemaName;

    /// <summary>Audited actions (#182) are saved with the change they describe.</summary>
    protected override bool WritesAuditLog => true;

    /// <summary>
    /// After a saved change to a gym or to who is what there (status, roles, staff locations), the tenant filter's
    /// cache for that gym is dropped, so the change applies to the very next request. Done here, not in each handler,
    /// so a future feature can't forget it.
    /// </summary>
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        var affectedGyms = ChangeTracker.Entries()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .Select(e => e.Entity switch
            {
                Gym gym => gym.Id,
                GymUser gymUser => gymUser.GymId,
                GymUserRole role => role.GymId,
                StaffLocation location => location.GymId,
                _ => (Guid?)null,
            })
            .OfType<Guid>()
            .Distinct()
            .ToList();

        var result = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        foreach (var gymId in affectedGyms)
        {
            accessCache.InvalidateGym(gymId);
        }

        return result;
    }
}
