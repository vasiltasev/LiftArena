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

    public DbSet<StripeCustomer> StripeCustomers => Set<StripeCustomer>();

    public DbSet<PromoCode> PromoCodes => Set<PromoCode>();

    public DbSet<MembershipFreeze> Freezes => Set<MembershipFreeze>();

    public DbSet<PaymentRefund> Refunds => Set<PaymentRefund>();

    public DbSet<TrainerAssignment> TrainerAssignments => Set<TrainerAssignment>();

    public DbSet<PlatformPlan> PlatformPlans => Set<PlatformPlan>();

    public DbSet<GymSubscription> GymSubscriptions => Set<GymSubscription>();

    protected override string Schema => SchemaName;

    /// <summary>Audited actions (#182) are saved with the change they describe.</summary>
    protected override bool WritesAuditLog => true;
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
        builder.Property(p => p.StripeProductRef).HasMaxLength(64);
        builder.Property(p => p.StripePriceRef).HasMaxLength(64);
        builder.Property(p => p.StripePriceKey).HasMaxLength(64);
        builder.Ignore(p => p.CurrentPriceKey);
        builder.Ignore(p => p.NeedsStripePrice);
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
        builder.Property(m => m.StripeSubscriptionRef).HasMaxLength(64);
        builder.HasIndex(m => m.StripeSubscriptionRef).IsUnique().HasFilter("stripe_subscription_ref IS NOT NULL");
        builder.Ignore(m => m.IsIncomplete);
        builder.HasIndex(m => m.PromoCodeId).HasFilter("promo_code_id IS NOT NULL");
        builder.Property(m => m.CommitmentOverrideReason).HasMaxLength(500);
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
        builder.Property(p => p.StripeInvoiceRef).HasMaxLength(64);
        builder.Property(p => p.StripePaymentIntentRef).HasMaxLength(64);

        // A Stripe payment is recorded once, however often its webhook arrives (price and joining fee are two kinds).
        builder.HasIndex(p => new { p.StripeInvoiceRef, p.Kind }).IsUnique().HasFilter("stripe_invoice_ref IS NOT NULL");
        builder.HasIndex(p => new { p.StripePaymentIntentRef, p.Kind }).IsUnique().HasFilter("stripe_payment_intent_ref IS NOT NULL");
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

internal sealed class StripeCustomerConfiguration : IEntityTypeConfiguration<StripeCustomer>
{
    public void Configure(EntityTypeBuilder<StripeCustomer> builder)
    {
        builder.ToTable("stripe_customers");
        builder.HasKey(c => c.GymUserId);
        builder.Property(c => c.CustomerRef).HasMaxLength(64);
    }
}

internal sealed class PromoCodeConfiguration : IEntityTypeConfiguration<PromoCode>
{
    public void Configure(EntityTypeBuilder<PromoCode> builder)
    {
        builder.ToTable("promo_codes");
        builder.Property(p => p.Code).HasMaxLength(30);
        builder.HasIndex(p => new { p.GymId, p.Code }).IsUnique();
        builder.Property(p => p.Duration).HasMaxLength(20);
        builder.Property(p => p.StripeCouponRef).HasMaxLength(64);
        builder.Ignore(p => p.IsPercent);
        builder.HasMany(p => p.Plans).WithOne().HasForeignKey(p => p.PromoCodeId);
        builder.Navigation(p => p.Plans).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class PromoCodePlanConfiguration : IEntityTypeConfiguration<PromoCodePlan>
{
    public void Configure(EntityTypeBuilder<PromoCodePlan> builder)
    {
        builder.ToTable("promo_code_plans");
        builder.HasKey(p => new { p.PromoCodeId, p.PlanId });
        builder.HasOne<Plan>().WithMany().HasForeignKey(p => p.PlanId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class MembershipFreezeConfiguration : IEntityTypeConfiguration<MembershipFreeze>
{
    public void Configure(EntityTypeBuilder<MembershipFreeze> builder)
    {
        builder.ToTable("membership_freezes");
        builder.HasOne<MemberPlan>().WithMany().HasForeignKey(f => f.MemberPlanId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(f => f.MemberPlanId);
        builder.Property(f => f.Reason).HasMaxLength(500);
        builder.Ignore(f => f.Days);
    }
}

internal sealed class PaymentRefundConfiguration : IEntityTypeConfiguration<PaymentRefund>
{
    public void Configure(EntityTypeBuilder<PaymentRefund> builder)
    {
        builder.ToTable("payment_refunds");
        builder.HasOne<Payment>().WithMany().HasForeignKey(r => r.PaymentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(r => r.PaymentId);
        builder.Property(r => r.Reason).HasMaxLength(500);
        builder.Property(r => r.StripeRefundRef).HasMaxLength(64);
    }
}

internal sealed class TrainerAssignmentConfiguration : IEntityTypeConfiguration<TrainerAssignment>
{
    public void Configure(EntityTypeBuilder<TrainerAssignment> builder)
    {
        builder.ToTable("trainer_assignments");
        builder.Property(a => a.Type).HasMaxLength(20);
        builder.HasOne<MemberPlan>().WithMany().HasForeignKey(a => a.MemberPlanId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(a => a.TrainerGymUserId); // "this trainer's members"
        builder.HasIndex(a => a.MemberGymUserId);
        // One open-ended assignment per plan: retried webhooks can't add a second. A planned trainer change (#130) ends
        // the current one at the renewal, so the future one is the only open-ended row.
        builder.HasIndex(a => a.MemberPlanId).IsUnique().HasFilter("member_plan_id IS NOT NULL AND ends_at IS NULL");
        builder.Property(a => a.AssignReason).HasMaxLength(500);
        // One running personal assignment per trainer and member (#129): a redelivered "appointment confirmed" can't add a second.
        builder.HasIndex(a => new { a.TrainerGymUserId, a.MemberGymUserId }).IsUnique().HasFilter("type = 'Personal' AND ends_at IS NULL")
            .HasDatabaseName("ix_trainer_assignments_personal");
    }
}

internal sealed class PlatformPlanConfiguration : IEntityTypeConfiguration<PlatformPlan>
{
    public void Configure(EntityTypeBuilder<PlatformPlan> builder)
    {
        builder.ToTable("platform_plans");
        builder.Property(p => p.Code).HasMaxLength(20);
        builder.HasIndex(p => p.Code).IsUnique();
        builder.Property(p => p.Name).HasMaxLength(50);
        builder.Property(p => p.AnalyticsLevel).HasMaxLength(10);
        builder.Property(p => p.StripeProductRef).HasMaxLength(64);
        builder.Property(p => p.StripeMonthlyPriceRef).HasMaxLength(64);
        builder.Property(p => p.StripeYearlyPriceRef).HasMaxLength(64);
    }
}

internal sealed class GymSubscriptionConfiguration : IEntityTypeConfiguration<GymSubscription>
{
    public void Configure(EntityTypeBuilder<GymSubscription> builder)
    {
        builder.ToTable("gym_subscriptions");
        builder.HasKey(s => s.GymId); // one per gym
        builder.HasOne<PlatformPlan>().WithMany().HasForeignKey(s => s.PlatformPlanId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(s => s.Interval).HasMaxLength(10);
        builder.Property(s => s.Provider).HasMaxLength(20);
        builder.Property(s => s.Status).HasMaxLength(20);
        builder.Property(s => s.StripeCustomerRef).HasMaxLength(64);
        builder.Property(s => s.StripeSubscriptionRef).HasMaxLength(64);
        builder.HasIndex(s => s.StripeSubscriptionRef).IsUnique().HasFilter("stripe_subscription_ref IS NOT NULL");
        builder.Ignore(s => s.PaysByCard);
    }
}
