using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Domain;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Tenancy.Persistence;

/// <summary>Tenancy's own DbContext and schema. Other modules never use it; they ask <c>ITenancyApi</c>.</summary>
internal sealed class TenancyDbContext(DbContextOptions<TenancyDbContext> options, ITenantContext tenant)
    : ModuleDbContext(options, tenant)
{
    public const string SchemaName = "tenancy";

    public DbSet<Gym> Gyms => Set<Gym>();

    public DbSet<GymUser> GymUsers => Set<GymUser>();

    public DbSet<Location> Locations => Set<Location>();

    public DbSet<GymBranding> Brandings => Set<GymBranding>();

    protected override string Schema => SchemaName;
}
