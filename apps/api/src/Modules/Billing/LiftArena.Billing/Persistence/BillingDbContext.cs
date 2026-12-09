using LiftArena.Billing.Domain;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LiftArena.Billing.Persistence;

/// <summary>Billing's own DbContext and schema. Other modules ask <c>IBillingApi</c>.</summary>
internal sealed class BillingDbContext(DbContextOptions<BillingDbContext> options, ITenantContext tenant) : ModuleDbContext(options, tenant)
{
    public const string SchemaName = "billing";

    public DbSet<Service> Services => Set<Service>();

    public DbSet<Plan> Plans => Set<Plan>();

    protected override string Schema => SchemaName;
}

internal sealed class ServiceConfiguration : IEntityTypeConfiguration<Service>
{
    public void Configure(EntityTypeBuilder<Service> builder)
    {
        builder.ToTable("services");
        builder.Property(s => s.Name).HasMaxLength(100);
        builder.Property(s => s.Kind).HasMaxLength(20);
        builder.Property(s => s.Description).HasMaxLength(500);
    }
}

internal sealed class PlanConfiguration : IEntityTypeConfiguration<Plan>
{
    public void Configure(EntityTypeBuilder<Plan> builder)
    {
        builder.ToTable("plans");
        builder.Property(p => p.Name).HasMaxLength(100);
        builder.Property(p => p.Description).HasMaxLength(1000);
        builder.Property(p => p.BillingType).HasMaxLength(20);
        builder.Property(p => p.Interval).HasMaxLength(10);
        builder.Property(p => p.LocationAccess).HasMaxLength(20);
        builder.HasMany(p => p.Entitlements).WithOne().HasForeignKey(e => e.PlanId);
        builder.HasMany(p => p.Locations).WithOne().HasForeignKey(l => l.PlanId);
    }
}

internal sealed class PlanEntitlementConfiguration : IEntityTypeConfiguration<PlanEntitlement>
{
    public void Configure(EntityTypeBuilder<PlanEntitlement> builder)
    {
        builder.ToTable("plan_entitlements");
        builder.HasKey(e => new { e.PlanId, e.ServiceId });
        builder.HasOne<Service>().WithMany().HasForeignKey(e => e.ServiceId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(e => e.AllowanceType).HasMaxLength(20);
        builder.Property(e => e.Period).HasMaxLength(10);
    }
}

internal sealed class PlanLocationConfiguration : IEntityTypeConfiguration<PlanLocation>
{
    public void Configure(EntityTypeBuilder<PlanLocation> builder)
    {
        builder.ToTable("plan_locations");
        builder.HasKey(l => new { l.PlanId, l.LocationId }); // no FK: locations live in another module (IDs only)
    }
}
