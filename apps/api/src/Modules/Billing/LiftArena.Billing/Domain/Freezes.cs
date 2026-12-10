using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Billing.Domain;

/// <summary>
/// One freeze of a member plan (#36), in the gym's local dates, both days included. Kept as history: the days frozen in a
/// membership year count against the offer's <see cref="Plan.MaxFreezeDaysPerYear"/>.
/// </summary>
internal sealed class MembershipFreeze : Entity, ITenantScoped
{
    private MembershipFreeze(Guid gymId, Guid memberPlanId, DateOnly startsOn, DateOnly endsOn, string? reason, Guid requestedByGymUserId)
    {
        GymId = gymId;
        MemberPlanId = memberPlanId;
        StartsOn = startsOn;
        EndsOn = endsOn;
        Reason = reason;
        RequestedByGymUserId = requestedByGymUserId;
    }

    public Guid GymId { get; private set; }

    public Guid MemberPlanId { get; private set; }

    public DateOnly StartsOn { get; private set; }

    /// <summary>The last frozen day (included).</summary>
    public DateOnly EndsOn { get; private set; }

    public int Days => EndsOn.DayNumber - StartsOn.DayNumber + 1;

    public string? Reason { get; private set; }

    /// <summary>The member themselves, or the staff member who froze it for them.</summary>
    public Guid RequestedByGymUserId { get; private set; }

    public static MembershipFreeze Create(Guid gymId, Guid memberPlanId, DateOnly startsOn, DateOnly endsOn, string? reason, Guid requestedBy) =>
        new(gymId, memberPlanId, startsOn, endsOn, reason, requestedBy);

    /// <summary>Unfrozen early: <paramref name="lastDay"/> is now the last frozen day.</summary>
    public void EndEarly(DateOnly lastDay) => EndsOn = lastDay;
}

/// <summary>What a valid freeze request turns into: the frozen instants and how many days the paid period moves.</summary>
internal sealed record FreezePlan(DateTimeOffset From, DateTimeOffset Until, int Days);

/// <summary>
/// The freeze rules (#36) as pure functions, unit-tested without a database:
/// <list type="bullet">
/// <item>Running recurring plans whose offer allows freezes; not while payment is overdue or the plan is ending.</item>
/// <item>One freeze at a time (current or upcoming).</item>
/// <item>It starts today or later and inside the paid period (a freeze moves that period's end).</item>
/// <item>Days are counted per membership year (from the plan's start date), in the year the freeze starts.</item>
/// </list>
/// </summary>
internal static class FreezeRules
{
    public static (FreezePlan? Plan, Error? Error, string? Field) Check(
        MemberPlan memberPlan, Plan plan, IEnumerable<MembershipFreeze> history, DateOnly startsOn, DateOnly endsOn, DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(memberPlan);
        ArgumentNullException.ThrowIfNull(plan);
        if (!memberPlan.IsRunning(now) || memberPlan.Status == MemberPlanStatus.PastDue || memberPlan.CancelAtPeriodEnd || plan.MaxFreezeDaysPerYear <= 0)
        {
            return (null, BillingErrors.CantFreeze, null);
        }

        if (memberPlan.FrozenUntil > now)
        {
            return (null, BillingErrors.FreezeExists, null);
        }

        var today = GymTime.Today(now, zone);
        var from = GymTime.LocalMidnight(startsOn, zone);
        if (startsOn < today || startsOn < GymTime.Today(memberPlan.StartedAt, zone) || from >= memberPlan.CurrentPeriodEnd)
        {
            return (null, null, "startsOn");
        }

        if (endsOn < startsOn)
        {
            return (null, null, "endsOn");
        }

        var days = endsOn.DayNumber - startsOn.DayNumber + 1;
        if (UsedInYearOf(memberPlan, history, startsOn, zone) + days > plan.MaxFreezeDaysPerYear)
        {
            return (null, BillingErrors.FreezeLimit, null);
        }

        return (new FreezePlan(from, GymTime.LocalMidnight(endsOn.AddDays(1), zone), days), null, null);
    }

    /// <summary>Freeze days still allowed in the membership year that contains <paramref name="at"/>.</summary>
    public static int DaysLeft(MemberPlan memberPlan, Plan plan, IEnumerable<MembershipFreeze> history, DateTimeOffset at, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return Math.Max(0, plan.MaxFreezeDaysPerYear - UsedInYearOf(memberPlan, history, GymTime.Today(at, zone), zone));
    }

    /// <summary>
    /// Freeze days in the membership year that contains <paramref name="day"/>. Years are counted in the gym's local dates
    /// from the plan's first day, so a freeze starting on that very day (at local midnight, before the moment it was
    /// bought) counts too.
    /// </summary>
    private static int UsedInYearOf(MemberPlan memberPlan, IEnumerable<MembershipFreeze> history, DateOnly day, TimeZoneInfo zone)
    {
        var yearStart = GymTime.Today(memberPlan.StartedAt, zone);
        while (yearStart.AddYears(1) <= day)
        {
            yearStart = yearStart.AddYears(1);
        }

        var yearEnd = yearStart.AddYears(1);
        return history.Where(f => f.MemberPlanId == memberPlan.Id && f.StartsOn >= yearStart && f.StartsOn < yearEnd).Sum(f => f.Days);
    }
}

/// <summary>Local dates of the gym ↔ UTC instants (Postgres timestamptz takes UTC only).</summary>
internal static class GymTime
{
    public static DateOnly Today(DateTimeOffset now, TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);

    public static DateTimeOffset LocalMidnight(DateOnly date, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var midnight = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(midnight, zone.GetUtcOffset(midnight)).ToUniversalTime();
    }
}

/// <summary>
/// Money given back for a payment (#36, Owner / Manager): through Stripe for card payments, or handed back in cash and
/// recorded. A refund never cancels the plan (a separate decision).
/// </summary>
internal sealed class PaymentRefund : Entity, ITenantScoped
{
    private PaymentRefund(Guid gymId, Guid paymentId, string? reason)
    {
        GymId = gymId;
        PaymentId = paymentId;
        Reason = reason;
    }

    public Guid GymId { get; private set; }

    public Guid PaymentId { get; private set; }

    public Money Amount { get; private set; }

    public string? Reason { get; private set; }

    public Guid RefundedByGymUserId { get; private set; }

    /// <summary>Card payments: Stripe's refund.</summary>
    public string? StripeRefundRef { get; private set; }

    public DateTimeOffset RefundedAt { get; private set; }

    public static PaymentRefund Create(Guid gymId, Guid paymentId, Money amount, string? reason, Guid by, string? stripeRefundRef, DateTimeOffset at) =>
        new(gymId, paymentId, reason) { Amount = amount, RefundedByGymUserId = by, StripeRefundRef = stripeRefundRef, RefundedAt = at };
}
