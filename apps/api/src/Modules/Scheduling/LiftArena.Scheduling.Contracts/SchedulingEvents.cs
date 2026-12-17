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

/// <param name="Automatic">Booked by the waitlist itself (true) or claimed by the person ("first to claim").</param>
[EventName("scheduling.waitlist_promoted")]
public sealed record WaitlistPromoted(Guid EntryId, Guid ClassSessionId, Guid GymUserId, Guid BookingId, bool Automatic, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>A spot opened close to the class (#124): everyone waiting is told, the first to claim it gets it.</summary>
[EventName("scheduling.spot_open_to_claim")]
public sealed record SpotOpenToClaim(Guid ClassSessionId, IReadOnlyList<Guid> WaitingGymUserIds, DateTimeOffset StartsAt, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>Too many no-shows (#125): the member can't book classes until <paramref name="Until"/> (notice in Phase 3).</summary>
[EventName("scheduling.member_blocked")]
public sealed record MemberBlockedFromBooking(Guid RestrictionId, Guid GymUserId, DateTimeOffset Until, int NoShows, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>The minimum group size check ran (#49); the trainer is told either way (Phase 3). Not running → also ClassCancelled.</summary>
[EventName("scheduling.minimum_group_checked")]
public sealed record MinimumGroupChecked(Guid ClassSessionId, Guid TrainerGymUserId, int Booked, int Minimum, bool Runs, DateTimeOffset StartsAt, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>A member asked a provider for an appointment that needs approval (#126); the provider is told (Phase 3).</summary>
[EventName("scheduling.appointment_requested")]
public sealed record AppointmentRequested(Guid AppointmentId, Guid ProviderGymUserId, Guid MemberGymUserId, Guid ServiceId, DateTimeOffset StartsAt, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>An appointment is confirmed: booked instantly, or approved by the provider.</summary>
[EventName("scheduling.appointment_confirmed")]
public sealed record AppointmentConfirmed(Guid AppointmentId, Guid ProviderGymUserId, Guid MemberGymUserId, Guid ServiceId, DateTimeOffset StartsAt, DateTimeOffset OccurredAt) : IDomainEvent;

[EventName("scheduling.appointment_declined")]
public sealed record AppointmentDeclined(Guid AppointmentId, Guid ProviderGymUserId, Guid MemberGymUserId, DateTimeOffset StartsAt, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>A request nobody answered in time; the use went back to the member's plan.</summary>
[EventName("scheduling.appointment_expired")]
public sealed record AppointmentExpired(Guid AppointmentId, Guid ProviderGymUserId, Guid MemberGymUserId, DateTimeOffset StartsAt, DateTimeOffset OccurredAt) : IDomainEvent;

[EventName("scheduling.appointment_cancelled")]
public sealed record AppointmentCancelled(Guid AppointmentId, Guid ProviderGymUserId, Guid MemberGymUserId, Guid CancelledByGymUserId, DateTimeOffset StartsAt, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>A booked class starts in about 2 hours (#167): the member is reminded once.</summary>
[EventName("scheduling.class_starting_soon")]
public sealed record ClassStartingSoon(Guid BookingId, Guid ClassSessionId, Guid GymUserId, DateTimeOffset StartsAt, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>A confirmed appointment starts in about 2 hours (#167): the member is reminded once.</summary>
[EventName("scheduling.appointment_starting_soon")]
public sealed record AppointmentStartingSoon(Guid AppointmentId, Guid ProviderGymUserId, Guid MemberGymUserId, DateTimeOffset StartsAt, DateTimeOffset OccurredAt) : IDomainEvent;
