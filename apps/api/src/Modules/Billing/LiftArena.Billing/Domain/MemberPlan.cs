using LiftArena.Billing.Contracts;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Billing.Domain;

internal enum MemberPlanStatus
{
    /// <summary>
    /// Bought by card, waiting for Stripe to confirm the first payment (#35). Not usable and not shown in lists: only the
    /// paid webhook makes it Active, never the app.
    /// </summary>
    Incomplete,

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

    /// <summary>Card plans: the Stripe subscription on the gym's account (recurring) or null (one-time payment).</summary>
    public string? StripeSubscriptionRef { get; private set; }

    /// <summary>The joining fee charged with the first payment (0 = none): split into its own Payment row when it's paid.</summary>
    public Money FirstJoiningFee { get; private set; }

    /// <summary>The promo code used for this purchase (#35), if any. Counts towards the code's limit once the plan is paid.</summary>
    public Guid? PromoCodeId { get; private set; }

    /// <summary>Set when an Owner or Manager lets the member cancel before <see cref="CommitmentEndsAt"/> (#36).</summary>
    public DateTimeOffset? CommitmentOverriddenAt { get; private set; }

    public Guid? CommitmentOverriddenByGymUserId { get; private set; }

    public string? CommitmentOverrideReason { get; private set; }

    /// <summary>The current or next freeze (#36): not usable in [FrozenFrom, FrozenUntil). History is in membership_freezes.</summary>
    public DateTimeOffset? FrozenFrom { get; private set; }

    public DateTimeOffset? FrozenUntil { get; private set; }

    /// <summary>The trainer chosen for a semi-personal offer (#37); the assignment is created when the plan is paid.</summary>
    public Guid? TrainerGymUserId { get; private set; }

    /// <summary>A manager moved the member to another trainer (#130).</summary>
    public void ChangeTrainer(Guid trainerGymUserId) => TrainerGymUserId = trainerGymUserId;

    public bool IsIncomplete => Status == MemberPlanStatus.Incomplete;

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
            FirstJoiningFee = Money.Zero(plan.Price.Currency),
        };
        return memberPlan;
    }

    /// <summary>A card purchase (#35): waits as Incomplete until Stripe's paid webhook calls <see cref="ActivateByCard"/>.</summary>
    public static MemberPlan StartByCard(Guid gymId, Guid gymUserId, Plan plan, Money joiningFee, DateTimeOffset at, Guid? promoCodeId = null)
    {
        var memberPlan = Start(gymId, gymUserId, plan, PaymentProviderKind.Stripe, at);
        memberPlan.Status = MemberPlanStatus.Incomplete;
        memberPlan.FirstJoiningFee = joiningFee;
        memberPlan.PromoCodeId = promoCodeId;
        return memberPlan;
    }

    public void LinkSubscription(string subscriptionRef) => StripeSubscriptionRef = subscriptionRef;

    public void ChooseTrainer(Guid? trainerGymUserId) => TrainerGymUserId = trainerGymUserId;

    /// <summary>
    /// Stripe confirmed a payment for the period [<paramref name="periodStart"/>, <paramref name="periodEnd"/>): the first
    /// one activates the plan (from the moment it was paid), later ones are renewals. Periods come from Stripe, so our dates
    /// never drift from what the member is billed for.
    /// </summary>
    public void ActivateByCard(Plan plan, DateTimeOffset periodStart, DateTimeOffset? periodEnd)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (Status == MemberPlanStatus.Incomplete)
        {
            StartedAt = periodStart;
            CommitmentEndsAt = plan.MinimumCommitmentMonths > 0 ? periodStart.AddMonths(plan.MinimumCommitmentMonths) : null;
        }

        CurrentPeriodStart = periodStart;
        CurrentPeriodEnd = periodEnd ?? PeriodEnd(plan, periodStart);
        Status = MemberPlanStatus.Active;
        PastDueSince = null;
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
        UndoCancel(); // renewing means staying
    }

    /// <summary>
    /// Not cancelled, expired or waiting for its first payment, and its paid period hasn't ended: the plan the lifecycle
    /// actions (cancel, freeze) work on.
    /// </summary>
    public bool IsRunning(DateTimeOffset now) =>
        Status is not (MemberPlanStatus.Incomplete or MemberPlanStatus.Cancelled or MemberPlanStatus.Expired) && CurrentPeriodEnd > now;

    /// <summary>
    /// Can it be set to end at the end of the paid period (#36)? Recurring plans only (a pass simply runs out), and not
    /// before the minimum commitment: the period it would end with must reach <see cref="CommitmentEndsAt"/>, unless an
    /// Owner or Manager overrode the commitment.
    /// </summary>
    public Error? CheckCancel(Plan plan, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!IsRunning(now) || plan.BillingType != BillingType.Recurring)
        {
            return BillingErrors.CantCancel;
        }

        return CommitmentEndsAt > CurrentPeriodEnd && CommitmentOverriddenAt is null ? BillingErrors.CommitmentNotOver : null;
    }

    /// <summary>Ends at <see cref="CurrentPeriodEnd"/>: no renewal (Stripe ends the subscription then; the desk doesn't renew).</summary>
    public void CancelAtEndOfPeriod(string? reason)
    {
        CancelAtPeriodEnd = true;
        CancellationReason = reason;
    }

    public void UndoCancel()
    {
        CancelAtPeriodEnd = false;
        CancellationReason = null;
    }

    /// <summary>An Owner or Manager lets the member leave before the minimum commitment (kept on the plan, with who and why).</summary>
    public void OverrideCommitment(Guid byGymUserId, string reason, DateTimeOffset at)
    {
        CommitmentOverriddenAt = at;
        CommitmentOverriddenByGymUserId = byGymUserId;
        CommitmentOverrideReason = reason;
    }

    /// <summary>
    /// A freeze from <paramref name="from"/> to <paramref name="until"/> (#36): not usable then, and the paid period moves
    /// <paramref name="days"/> later, so the member loses nothing (the next charge or the end date moves with it).
    /// </summary>
    public void Freeze(DateTimeOffset from, DateTimeOffset until, int days)
    {
        FrozenFrom = from;
        FrozenUntil = until;
        CurrentPeriodEnd = CurrentPeriodEnd.AddDays(days);
    }

    /// <summary>A freeze removed (not started) or ended early: the days not frozen come off the period again.</summary>
    public void EndFreeze(DateTimeOffset? until, int daysGivenBack)
    {
        FrozenFrom = until is null ? null : FrozenFrom;
        FrozenUntil = until;
        CurrentPeriodEnd = CurrentPeriodEnd.AddDays(-daysGivenBack);
    }

    public bool IsFrozenAt(DateTimeOffset at) => FrozenFrom <= at && at < FrozenUntil;

    public void Cancel(DateTimeOffset at, string? reason)
    {
        Status = MemberPlanStatus.Cancelled;
        CancelAtPeriodEnd = false;
        CancelledAt = at;
        CancellationReason ??= reason;
    }

    /// <summary>Money was taken for this plan (a sale or a renewal): the receipt email goes out through the outbox.</summary>
    public void Paid(Guid receiptId, DateTimeOffset at) => Raise(new PaymentsRecorded(receiptId, GymUserId, at));

    public void MarkPastDue(DateTimeOffset since, string planName)
    {
        Status = MemberPlanStatus.PastDue;
        if (PastDueSince is null)
        {
            PastDueSince = since;
            Raise(new MemberPaymentFailed(Id, GymUserId, planName, since)); // the first failure of this period (#167)
        }
    }

    /// <summary>Notices already sent for this period (#167): the end they were about, so each goes once.</summary>
    public DateTimeOffset? ExpiryNoticeFor { get; private set; }

    public DateTimeOffset? GraceNoticeFor { get; private set; }

    public void NoticeExpiry(string planName, DateTimeOffset now)
    {
        ExpiryNoticeFor = CurrentPeriodEnd;
        Raise(new MembershipExpiringSoon(Id, GymUserId, planName, CurrentPeriodEnd, now));
    }

    public void NoticeGraceEnding(string planName, DateTimeOffset graceEnds, DateTimeOffset now)
    {
        GraceNoticeFor = graceEnds;
        Raise(new GracePeriodEnding(Id, GymUserId, planName, graceEnds, now));
    }

    /// <summary>
    /// What the plan is right now, whatever a background job last wrote: a plan whose period ran out is expired at once.
    /// Not started yet counts as not usable (null).
    /// </summary>
    public MemberPlanStatus? EffectiveStatus(DateTimeOffset at) =>
        StartedAt > at || Status == MemberPlanStatus.Incomplete ? null
        : Status is MemberPlanStatus.Cancelled or MemberPlanStatus.Expired ? Status
        : CurrentPeriodEnd <= at ? MemberPlanStatus.Expired
        : IsFrozenAt(at) ? MemberPlanStatus.Frozen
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
