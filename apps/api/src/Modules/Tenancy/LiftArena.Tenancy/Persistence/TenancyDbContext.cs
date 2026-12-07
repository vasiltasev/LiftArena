using LiftArena.SharedKernel.Persistence;
using LiftArena.Tenancy.Domain;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Tenancy.Persistence;

/// <summary>Tenancy's own DbContext and schema. Other modules never use it; they ask <c>ITenancyApi</c>.</summary>
internal sealed class TenancyDbContext(DbContextOptions<TenancyDbContext> options) : ModuleDbContext(options)
{
    public const string SchemaName = "tenancy";

    public DbSet<Gym> Gyms => Set<Gym>();

    protected override string Schema => SchemaName;
}
