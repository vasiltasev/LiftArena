using LiftArena.SharedKernel.Domain;

namespace LiftArena.Tenancy.Contracts;

/// <summary>
/// A new gym started its trial (self-serve onboarding). Public so other modules can react through the outbox, e.g.
/// Billing preparing the trial, Notifications sending the welcome email.
/// </summary>
[EventName("tenancy.gym_created")]
public sealed record GymCreated(Guid GymId, string Slug, string Name, DateTimeOffset OccurredAt) : IDomainEvent;
