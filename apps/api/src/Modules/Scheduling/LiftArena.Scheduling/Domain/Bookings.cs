using LiftArena.Scheduling.Contracts;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Contracts;

namespace LiftArena.Scheduling.Domain;

internal enum BookingStatus
{
    Booked,
    Cancelled,
    LateCancelled,
    Attended,
    NoShow,
}

/// <summary>
/// A member's place in a class (#123, flow 5). The spot itself is counted on <see cref="ClassSession.BookedCount"/> by one
/// atomic statement; this row says whose it is and which plan paid for it. One active booking per person per class
/// (partial unique index).
/// </summary>
internal sealed class ClassBooking : Entity, ITenantScoped
{
    private ClassBooking(Guid gymId, Guid classSessionId, Guid gymUserId)
    {
        GymId = gymId;
        ClassSessionId = classSessionId;
        GymUserId = gymUserId;
    }

    public Guid GymId { get; private set; }

    public Guid ClassSessionId { get; private set; }

    public Guid GymUserId { get; private set; }

    /// <summary>The plan whose allowance the booking used (null until Billing has decided).</summary>
    public Guid? MemberPlanId { get; private set; }

    public BookingStatus Status { get; private set; } = BookingStatus.Booked;

    public DateTimeOffset BookedAt { get; private set; }

    /// <summary>When the 2-hour reminder went out (#167), so it goes once.</summary>
    public DateTimeOffset? RemindedAt { get; private set; }

    public void Remind(DateTimeOffset startsAt, DateTimeOffset now)
    {
        RemindedAt = now;
        Raise(new ClassStartingSoon(Id, ClassSessionId, GymUserId, startsAt, now));
    }

    public DateTimeOffset? CancelledAt { get; private set; }

    public DateTimeOffset? AttendedAt { get; private set; }

    public static ClassBooking Book(ClassSession session, Guid gymUserId, DateTimeOffset now) =>
        new(session.GymId, session.Id, gymUserId) { BookedAt = now };

    public void PaidBy(Guid memberPlanId, ClassSession session)
    {
        MemberPlanId = memberPlanId;
        Raise(new ClassBooked(Id, ClassSessionId, GymUserId, session.StartsAt, BookedAt));
    }

    /// <summary>In time: the class goes back to the plan. Late: it stays used (the gym's rule).</summary>
    public void Cancel(bool inTime, DateTimeOffset now)
    {
        Status = inTime ? BookingStatus.Cancelled : BookingStatus.LateCancelled;
        CancelledAt = now;
        Raise(new BookingCancelled(Id, ClassSessionId, GymUserId, !inTime, now));
    }

    /// <summary>Marked by the trainer or desk, or by a check-in shortly before the class (#125).</summary>
    public void MarkAttended(DateTimeOffset now)
    {
        Status = BookingStatus.Attended;
        AttendedAt = now;
    }

    public void MarkNoShow()
    {
        Status = BookingStatus.NoShow;
        AttendedAt = null;
    }

    public bool CanBeMarked => Status is BookingStatus.Booked or BookingStatus.Attended or BookingStatus.NoShow;

    /// <summary>The gym cancelled the class: always free for the member (the class event tells them).</summary>
    public void CancelByGym(DateTimeOffset now)
    {
        Status = BookingStatus.Cancelled;
        CancelledAt = now;
    }
}

/// <summary>
/// A member who may not book classes for a while (#123 checks it; #125 creates them after no-shows and lets the desk
/// lift them early).
/// </summary>
internal sealed class BookingRestriction : Entity, ITenantScoped
{
    private BookingRestriction(Guid gymId, Guid gymUserId, string reason)
    {
        GymId = gymId;
        GymUserId = gymUserId;
        Reason = reason;
    }

    public Guid GymId { get; private set; }

    public Guid GymUserId { get; private set; }

    public string Reason { get; private set; }

    public DateTimeOffset StartsAt { get; private set; }

    public DateTimeOffset EndsAt { get; private set; }

    public DateTimeOffset? LiftedAt { get; private set; }

    public Guid? LiftedByGymUserId { get; private set; }

    public string? LiftReason { get; private set; }

    public const string NoShowsReason = "NoShows";

    public static BookingRestriction For(Guid gymId, Guid gymUserId, string reason, DateTimeOffset from, DateTimeOffset until) =>
        new(gymId, gymUserId, reason) { StartsAt = from, EndsAt = until };

    public static BookingRestriction ForNoShows(Guid gymId, Guid gymUserId, int noShows, DateTimeOffset now, int days)
    {
        var restriction = For(gymId, gymUserId, NoShowsReason, now, now.AddDays(days));
        restriction.Raise(new MemberBlockedFromBooking(restriction.Id, gymUserId, restriction.EndsAt, noShows, now));
        return restriction;
    }

    /// <summary>Lifted early by the desk or a manager, with the reason kept (e.g. "was ill, brought a doctor's note").</summary>
    public void Lift(Guid by, string reason, DateTimeOffset now)
    {
        LiftedAt = now;
        LiftedByGymUserId = by;
        LiftReason = reason.Trim();
    }

    public bool IsActiveAt(DateTimeOffset now) => LiftedAt is null && StartsAt <= now && now < EndsAt;
}

/// <summary>When no-shows block booking (#125, pure, unit-tested).</summary>
internal static class NoShowRules
{
    /// <param name="noShowStarts">When the classes started that the person missed (late cancellations included if the gym says so).</param>
    /// <param name="lastBlockStart">Start of the person's latest block: no-shows before it were already punished.</param>
    /// <returns>How many count now, and whether that reaches the limit.</returns>
    public static (int Count, bool Block) Evaluate(IEnumerable<DateTimeOffset> noShowStarts, DateTimeOffset now, BookingRules rules, DateTimeOffset? lastBlockStart)
    {
        var since = now.AddDays(-rules.NoShowWindowDays);
        if (lastBlockStart is { } block && block > since)
        {
            since = block;
        }

        var count = noShowStarts.Count(s => s >= since && s <= now);
        return (count, rules.NoShowLimit > 0 && count >= rules.NoShowLimit);
    }
}

/// <summary>When booking and cancelling are allowed (pure, unit-tested).</summary>
internal static class BookingWindow
{
    /// <returns>Null when booking is open now, else why not.</returns>
    public static Error? CheckBooking(DateTimeOffset startsAt, DateTimeOffset now, BookingRules rules) =>
        now < startsAt.AddDays(-rules.BookingOpensDaysBefore) ? SchedulingErrors.BookingNotOpen
        : now > startsAt.AddMinutes(-rules.BookingClosesMinutesBefore) ? SchedulingErrors.BookingClosed
        : null;

    /// <summary>Free cancellation (the class goes back to the plan) until the cutoff before the start.</summary>
    public static bool CancelsInTime(DateTimeOffset startsAt, DateTimeOffset now, BookingRules rules) =>
        now <= startsAt.AddHours(-rules.CancellationCutoffHours);
}
