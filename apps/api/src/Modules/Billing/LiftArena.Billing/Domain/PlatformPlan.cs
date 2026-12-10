using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Billing.Domain;

internal enum PlatformInterval
{
    Month,
    Year,
}

internal enum GymSubscriptionStatus
{
    /// <summary>Stripe Checkout started, nothing paid yet.</summary>
    Incomplete,
    Active,
    PastDue,
    Cancelled,
}

/// <summary>
/// A LiftArena plan for gyms (#38, CLAUDE.md "Platform plans"): price per month and per year (two months free), and the
/// limits that are checked in code from this table, never with if statements per plan. Seeded by the migration; the
/// Stripe product and prices on LiftArena's own account are created the first time someone chooses the plan.
/// </summary>
internal sealed class PlatformPlan : Entity, INotTenantScoped
{
    public const string Starter = "starter";
    public const string Pro = "pro";
    public const string Business = "business";

    private PlatformPlan(string code, string name)
    {
        Code = code;
        Name = name;
    }

    public string Code { get; private set; }

    public string Name { get; private set; }

    public Money MonthlyPrice { get; private set; }

    public Money YearlyPrice { get; private set; }

    /// <summary>Null = unlimited.</summary>
    public int? MaxLocations { get; private set; }

    public int? MaxActiveMembers { get; private set; }

    public int SmsMonthlyQuota { get; private set; }

    /// <summary>"Basic" or "Full" (analytics, Phase 4).</summary>
    public string AnalyticsLevel { get; private set; } = "Basic";

    public int SortOrder { get; private set; }

    public bool IsActive { get; private set; }

    public string? StripeProductRef { get; private set; }

    public string? StripeMonthlyPriceRef { get; private set; }

    public string? StripeYearlyPriceRef { get; private set; }

    public Money PriceFor(PlatformInterval interval) => interval == PlatformInterval.Year ? YearlyPrice : MonthlyPrice;

    public string? PriceRefFor(PlatformInterval interval) => interval == PlatformInterval.Year ? StripeYearlyPriceRef : StripeMonthlyPriceRef;

    public void LinkProduct(string productRef) => StripeProductRef = productRef;

    public void LinkPrice(PlatformInterval interval, string priceRef)
    {
        if (interval == PlatformInterval.Year)
        {
            StripeYearlyPriceRef = priceRef;
        }
        else
        {
            StripeMonthlyPriceRef = priceRef;
        }
    }
}

/// <summary>
/// A gym's LiftArena subscription (#38, ERD "GymSubscription"): by card through Stripe (Checkout, billing portal, kept in
/// step by Stripe's webhooks) or by bank transfer recorded by a platform admin ("paid until"). Gym.Status follows it
/// through <c>ITenancyApi.SetPlatformStatusAsync</c>.
/// </summary>
internal sealed class GymSubscription : Audited, ITenantScoped
{
    private GymSubscription(Guid gymId) => GymId = gymId;

    public Guid GymId { get; private set; }

    public Guid PlatformPlanId { get; private set; }

    public PlatformInterval Interval { get; private set; }

    public PaymentProviderKind Provider { get; private set; }

    public GymSubscriptionStatus Status { get; private set; }

    public string? StripeCustomerRef { get; private set; }

    public string? StripeSubscriptionRef { get; private set; }

    public DateTimeOffset? CurrentPeriodEnd { get; private set; }

    public bool CancelAtPeriodEnd { get; private set; }

    /// <summary>Bank transfer: the gym works until then.</summary>
    public DateTimeOffset? PaidUntil { get; private set; }

    public static GymSubscription For(Guid gymId, Guid planId) =>
        new(gymId) { PlatformPlanId = planId, Status = GymSubscriptionStatus.Incomplete, Provider = PaymentProviderKind.Stripe };

    public bool PaysByCard => Provider == PaymentProviderKind.Stripe && Status is GymSubscriptionStatus.Active or GymSubscriptionStatus.PastDue;

    public void LinkCustomer(string customerRef) => StripeCustomerRef = customerRef;

    /// <summary>What Stripe says about the subscription now (every platform webhook ends here).</summary>
    public void SyncFromStripe(Guid planId, PlatformInterval interval, string subscriptionRef, GymSubscriptionStatus status, DateTimeOffset? periodEnd, bool cancelAtPeriodEnd)
    {
        PlatformPlanId = planId;
        Interval = interval;
        Provider = PaymentProviderKind.Stripe;
        StripeSubscriptionRef = subscriptionRef;
        Status = status;
        CurrentPeriodEnd = periodEnd;
        CancelAtPeriodEnd = cancelAtPeriodEnd;
        PaidUntil = null;
    }

    /// <summary>A bank transfer recorded by a platform admin.</summary>
    public void PaidByTransfer(Guid planId, PlatformInterval interval, DateTimeOffset paidUntil)
    {
        PlatformPlanId = planId;
        Interval = interval;
        Provider = PaymentProviderKind.Manual;
        Status = GymSubscriptionStatus.Active;
        PaidUntil = paidUntil;
        CurrentPeriodEnd = paidUntil;
        CancelAtPeriodEnd = false;
    }

    /// <summary>Counts as paid at <paramref name="now"/>: a card subscription Stripe keeps alive, or a transfer not yet run out.</summary>
    public bool IsPaidAt(DateTimeOffset now) =>
        Provider == PaymentProviderKind.Manual ? Status == GymSubscriptionStatus.Active && PaidUntil > now : PaysByCard;
}
