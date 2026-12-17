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

/// <summary>A card renewal failed (#167): the member hears at once (urgent). Raised on the first failure of a period.</summary>
[EventName("billing.payment_failed")]
public sealed record MemberPaymentFailed(Guid MemberPlanId, Guid GymUserId, string PlanName, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>A plan renewed by hand (desk) ends within 3 days (#167): the member hears once per period.</summary>
[EventName("billing.membership_expiring_soon")]
public sealed record MembershipExpiringSoon(Guid MemberPlanId, Guid GymUserId, string PlanName, DateTimeOffset EndsAt, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>An overdue plan's grace period ends within a day (#167): after it the member can't get in.</summary>
[EventName("billing.grace_period_ending")]
public sealed record GracePeriodEnding(Guid MemberPlanId, Guid GymUserId, string PlanName, DateTimeOffset EndsAt, DateTimeOffset OccurredAt) : IDomainEvent;
