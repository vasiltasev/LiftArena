using LiftArena.SharedKernel.Domain;

namespace LiftArena.Scheduling.Contracts;

/// <summary>A member booked a class (#123). Notifications (Phase 3) confirm it.</summary>
[EventName("scheduling.class_booked")]
public sealed record ClassBooked(Guid BookingId, Guid ClassSessionId, Guid GymUserId, DateTimeOffset StartsAt, DateTimeOffset OccurredAt) : IDomainEvent;

/// <param name="Late">After the cancellation cutoff: the class stays used.</param>
[EventName("scheduling.booking_cancelled")]
public sealed record BookingCancelled(Guid BookingId, Guid ClassSessionId, Guid GymUserId, bool Late, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>The gym cancelled a class (#122 / #123): everyone booked is told (urgent notification in Phase 3).</summary>
[EventName("scheduling.class_cancelled")]
public sealed record ClassCancelled(Guid ClassSessionId, IReadOnlyList<Guid> BookedGymUserIds, string? Reason, DateTimeOffset StartsAt, DateTimeOffset OccurredAt) : IDomainEvent;
