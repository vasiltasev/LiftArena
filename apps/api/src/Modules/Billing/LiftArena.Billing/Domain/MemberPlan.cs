using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Billing.Domain;

internal enum MemberPlanStatus
{
    Active,

    /// <summary>A card payment failed; usable during the gym's grace period (counted from <see cref="MemberPlan.PastDueSince"/>).</summary>
    PastDue,

    Frozen,
    Cancelled,
    Expired,
}

internal enum PaymentProviderKind
{
    /// <summary>Cash or bank transfer recorded at the desk; renewed by hand.</summary>
    Manual,

    Stripe,
}

/// <summary>
/// Anything a member bought (#32, ADR 0003): one row per purchase, replacing separate subscription and pass tables. The
/// price is a copy taken at purchase, so changing the offer's price never changes what existing members pay. What the
/// plan includes is read from the offer (<see cref="Plan.Entitlements"/>).
/// </summary>
internal sealed class MemberPlan : Entity, ITenantScoped
{
    private MemberPlan(Guid gymId, Guid gymUserId, Guid planId)
    {
        GymId = gymId;
        GymUserId = gymUserId;
        PlanId = planId;
    }

    public Guid GymId { get; private set; }

    /// <summary>The member's presence at the gym (Tenancy). ID only: no foreign key across modules.</summary>
    public Guid GymUserId { get; private set; }

    public Guid PlanId { get; private set; }

    public PaymentProviderKind Provider { get; private set; }

    public Money Price { get; private set; }

    public MemberPlanStatus Status { get; private set; }

    public DateTimeOffset StartedAt { get; private set; }

    public DateTimeOffset CurrentPeriodStart { get; private set; }

    /// <summary>Renewal date for recurring plans, expiry for one-time ones (exclusive).</summary>
    public DateTimeOffset CurrentPeriodEnd { get; private set; }

    public DateTimeOffset? CommitmentEndsAt { get; private set; }

    public DateTimeOffset? PastDueSince { get; private set; }

    public bool CancelAtPeriodEnd { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    public string? CancellationReason { get; private set; }

    /// <summary>A purchase starting at <paramref name="startsAt"/>, for one billing period (recurring) or its validity (one-time).</summary>
    public static MemberPlan Start(Guid gymId, Guid gymUserId, Plan plan, PaymentProviderKind provider, DateTimeOffset startsAt)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var memberPlan = new MemberPlan(gymId, gymUserId, plan.Id)
        {
            Provider = provider,
            Price = plan.Price,
            Status = MemberPlanStatus.Active,
            StartedAt = startsAt,
            CurrentPeriodStart = startsAt,
            CurrentPeriodEnd = PeriodEnd(plan, startsAt),
            CommitmentEndsAt = plan.MinimumCommitmentMonths > 0 ? startsAt.AddMonths(plan.MinimumCommitmentMonths) : null,
        };
        return memberPlan;
    }

    /// <summary>One more billing period from the current end, or from <paramref name="now"/> if it already ran out.</summary>
    public void Renew(Plan plan, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var from = CurrentPeriodEnd > now ? CurrentPeriodEnd : now;
        CurrentPeriodStart = from;
        CurrentPeriodEnd = PeriodEnd(plan, from);
        Status = MemberPlanStatus.Active;
        PastDueSince = null;
    }

    /// <summary>Frozen: not usable until unfrozen (freezes with their limits come in #36).</summary>
    public void Freeze() => Status = MemberPlanStatus.Frozen;

    public void Unfreeze() => Status = MemberPlanStatus.Active;

    public void Cancel(DateTimeOffset at, string? reason)
    {
        Status = MemberPlanStatus.Cancelled;
        CancelledAt = at;
        CancellationReason = reason;
    }

    /// <summary>Money was taken for this plan (a sale or a renewal): the receipt email goes out through the outbox.</summary>
    public void Paid(Guid receiptId, DateTimeOffset at) => Raise(new PaymentsRecorded(receiptId, GymUserId, at));

    public void MarkPastDue(DateTimeOffset since)
    {
        Status = MemberPlanStatus.PastDue;
        PastDueSince ??= since;
    }

    /// <summary>
    /// What the plan is right now, whatever a background job last wrote: a plan whose period ran out is expired at once.
    /// Not started yet counts as not usable (null).
    /// </summary>
    public MemberPlanStatus? EffectiveStatus(DateTimeOffset at) =>
        StartedAt > at ? null
        : Status is MemberPlanStatus.Cancelled or MemberPlanStatus.Expired ? Status
        : CurrentPeriodEnd <= at ? MemberPlanStatus.Expired
        : Status;

    private static DateTimeOffset PeriodEnd(Plan plan, DateTimeOffset from) => plan.BillingType == BillingType.OneTime
        ? from.AddDays(plan.ValidityDays ?? 1)
        : plan.Interval == BillingInterval.Year ? from.AddYears(1) : from.AddMonths(1);
}

/// <summary>
/// The usage ledger (#32): −1 for a use, +1 for a refund (a class cancelled in time), each pointing at what caused it.
/// "Remaining" is always the allowance minus the ledger in the current period, never a counter that can drift.
/// </summary>
internal sealed class EntitlementUsage : Entity, ITenantScoped
{
    private EntitlementUsage(Guid gymId, Guid memberPlanId, Guid serviceId, int delta, string referenceType, Guid referenceId, DateTimeOffset occurredAt)
    {
        GymId = gymId;
        MemberPlanId = memberPlanId;
        ServiceId = serviceId;
        Delta = delta;
        ReferenceType = referenceType;
        ReferenceId = referenceId;
        OccurredAt = occurredAt;
    }

    public Guid GymId { get; private set; }

    public Guid MemberPlanId { get; private set; }

    public Guid ServiceId { get; private set; }

    public int Delta { get; private set; }

    /// <summary>What caused it: "CheckIn", "ClassBooking", "Appointment", "FacilityBooking".</summary>
    public string ReferenceType { get; private set; }

    public Guid ReferenceId { get; private set; }

    /// <summary>When the use happened (periods are counted on this, in the location's time zone).</summary>
    public DateTimeOffset OccurredAt { get; private set; }

    public static EntitlementUsage Use(Guid gymId, Guid memberPlanId, Guid serviceId, string referenceType, Guid referenceId, DateTimeOffset at) =>
        new(gymId, memberPlanId, serviceId, -1, referenceType, referenceId, at);

    public static EntitlementUsage Refund(Guid gymId, Guid memberPlanId, Guid serviceId, string referenceType, Guid referenceId, DateTimeOffset at) =>
        new(gymId, memberPlanId, serviceId, +1, referenceType, referenceId, at);
}
