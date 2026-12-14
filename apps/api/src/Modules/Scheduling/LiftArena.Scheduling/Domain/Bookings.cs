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

    public static BookingRestriction For(Guid gymId, Guid gymUserId, string reason, DateTimeOffset from, DateTimeOffset until) =>
        new(gymId, gymUserId, reason) { StartsAt = from, EndsAt = until };

    public bool IsActiveAt(DateTimeOffset now) => LiftedAt is null && StartsAt <= now && now < EndsAt;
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
