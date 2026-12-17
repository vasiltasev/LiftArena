using LiftArena.SharedKernel.Domain;

namespace LiftArena.Tenancy.Contracts;

/// <summary>
/// A new gym started its trial (self-serve onboarding). Public so other modules can react through the outbox, e.g.
/// Billing preparing the trial, Notifications sending the welcome email.
/// </summary>
[EventName("tenancy.gym_created")]
public sealed record GymCreated(Guid GymId, string Slug, string Name, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>A trial ends in <paramref name="DaysLeft"/> days and the gym has no plan yet (#38): the owners get a reminder.</summary>
[EventName("tenancy.trial_ending_soon")]
public sealed record TrialEndingSoon(Guid GymId, int DaysLeft, DateTimeOffset TrialEndsAt, DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>The gym's card payment to LiftArena failed (#167): its owners are told (in-app + email).</summary>
[EventName("tenancy.platform_payment_failed")]
public sealed record PlatformPaymentFailed(Guid GymId, DateTimeOffset OccurredAt) : IDomainEvent;
