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

    public DbSet<MemberPlan> MemberPlans => Set<MemberPlan>();

    public DbSet<EntitlementUsage> Usages => Set<EntitlementUsage>();

    public DbSet<Payment> Payments => Set<Payment>();

    public DbSet<GymPaymentAccount> PaymentAccounts => Set<GymPaymentAccount>();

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

internal sealed class MemberPlanConfiguration : IEntityTypeConfiguration<MemberPlan>
{
    public void Configure(EntityTypeBuilder<MemberPlan> builder)
    {
        builder.ToTable("member_plans");
        builder.HasOne<Plan>().WithMany().HasForeignKey(m => m.PlanId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(m => m.GymUserId); // "this person's plans": every CanUse
        builder.Property(m => m.Provider).HasMaxLength(20);
        builder.Property(m => m.Status).HasMaxLength(20);
        builder.Property(m => m.CancellationReason).HasMaxLength(500);
    }
}

internal sealed class EntitlementUsageConfiguration : IEntityTypeConfiguration<EntitlementUsage>
{
    public void Configure(EntityTypeBuilder<EntitlementUsage> builder)
    {
        builder.ToTable("entitlement_usages");
        builder.HasOne<MemberPlan>().WithMany().HasForeignKey(u => u.MemberPlanId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Service>().WithMany().HasForeignKey(u => u.ServiceId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(u => u.ReferenceType).HasMaxLength(40);

        // One use and at most one refund per thing that caused it: retries can't count twice.
        builder.HasIndex(u => new { u.MemberPlanId, u.ServiceId, u.ReferenceType, u.ReferenceId, u.Delta }).IsUnique();
    }
}

internal sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.ToTable("payments");
        builder.HasOne<MemberPlan>().WithMany().HasForeignKey(p => p.MemberPlanId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(p => new { p.GymId, p.PaidAt }); // the payments list, newest first
        builder.HasIndex(p => p.GymUserId);
        builder.HasIndex(p => p.ReceiptId);
        builder.Property(p => p.Kind).HasMaxLength(20);
        builder.Property(p => p.Method).HasMaxLength(20);
        builder.Property(p => p.Status).HasMaxLength(20);
        builder.Property(p => p.Description).HasMaxLength(200);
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

internal sealed class GymPaymentAccountConfiguration : IEntityTypeConfiguration<GymPaymentAccount>
{
    public void Configure(EntityTypeBuilder<GymPaymentAccount> builder)
    {
        builder.ToTable("gym_payment_accounts");
        builder.HasKey(a => a.GymId); // one per gym
        builder.Property(a => a.StripeAccountRef).HasMaxLength(64);
        builder.HasIndex(a => a.StripeAccountRef).IsUnique();
        builder.Ignore(a => a.Status);
    }
}
