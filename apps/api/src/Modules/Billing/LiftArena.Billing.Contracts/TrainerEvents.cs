using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Messaging;

namespace LiftArena.Billing.Contracts;

/// <summary>A member chose another semi-personal trainer from their next renewal (#130, flow 9); both trainers hear (Phase 3).</summary>
[EventName("billing.trainer_change_scheduled")]
public sealed record TrainerChangeScheduled(Guid MemberPlanId, Guid MemberGymUserId, Guid FromTrainerGymUserId, Guid ToTrainerGymUserId, DateTimeOffset From, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>The member changed their mind before the renewal, or the plan won't renew: they stay with their trainer.</summary>
[EventName("billing.trainer_change_cancelled")]
public sealed record TrainerChangeCancelled(Guid MemberPlanId, Guid MemberGymUserId, Guid FromTrainerGymUserId, Guid ToTrainerGymUserId, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>A manager moved the member to another trainer at once (e.g. the trainer left); the member hears (Phase 3).</summary>
[EventName("billing.trainer_reassigned")]
public sealed record TrainerReassigned(Guid MemberPlanId, Guid MemberGymUserId, Guid? FromTrainerGymUserId, Guid ToTrainerGymUserId, Guid ByGymUserId, string Reason, DateTimeOffset OccurredAt) : IDomainEvent;
