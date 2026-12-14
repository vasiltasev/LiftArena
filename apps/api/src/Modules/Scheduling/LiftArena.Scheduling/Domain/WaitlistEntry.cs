using LiftArena.Scheduling.Contracts;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Scheduling.Domain;

internal enum WaitlistStatus
{
    Waiting,
    Promoted,
    Left,
    Expired,
}

/// <summary>
/// A place in the queue for a full class (#124, CLAUDE.md Module 3). Earlier joiners come first. A freed spot is booked
/// for the first person automatically until <c>WaitlistPromotionCutoffHours</c> before the class; after that everyone
/// waiting may claim it and the first one wins. One waiting entry per person per class (partial unique index).
/// </summary>
internal sealed class WaitlistEntry : Entity, ITenantScoped
{
    private WaitlistEntry(Guid gymId, Guid classSessionId, Guid gymUserId)
    {
        GymId = gymId;
        ClassSessionId = classSessionId;
        GymUserId = gymUserId;
    }

    public Guid GymId { get; private set; }

    public Guid ClassSessionId { get; private set; }

    public Guid GymUserId { get; private set; }

    /// <summary>Sets the order (ERD: CreatedAt).</summary>
    public DateTimeOffset JoinedAt { get; private set; }

    public WaitlistStatus Status { get; private set; } = WaitlistStatus.Waiting;

    public DateTimeOffset? PromotedAt { get; private set; }

    public Guid? BookingId { get; private set; }

    public static WaitlistEntry Join(ClassSession session, Guid gymUserId, DateTimeOffset now) => new(session.GymId, session.Id, gymUserId) { JoinedAt = now };

    public void Promote(ClassBooking booking, bool automatic, DateTimeOffset now)
    {
        Status = WaitlistStatus.Promoted;
        PromotedAt = now;
        BookingId = booking.Id;
        Raise(new WaitlistPromoted(Id, ClassSessionId, GymUserId, booking.Id, automatic, now));
    }

    public void Leave() => Status = WaitlistStatus.Left;

    /// <summary>Couldn't be booked (no covering plan any more, blocked) or the class was cancelled.</summary>
    public void Expire() => Status = WaitlistStatus.Expired;
}
