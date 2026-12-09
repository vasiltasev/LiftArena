using LiftArena.SharedKernel.Domain;

namespace LiftArena.CheckIn.Contracts;

/// <summary>
/// Someone was let in (#41). Public, so other modules can react: Scheduling marks a class booking attended, the
/// real-time hub updates the front desk feed and occupancy (Phase 3).
/// </summary>
[EventName("checkin.checked_in")]
public sealed record CheckedIn(Guid CheckInId, Guid GymId, Guid LocationId, Guid GymUserId, DateTimeOffset OccurredAt) : IDomainEvent;
