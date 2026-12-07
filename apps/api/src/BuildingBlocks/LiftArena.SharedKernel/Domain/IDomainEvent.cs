namespace LiftArena.SharedKernel.Domain;

/// <summary>Something that happened in the domain, e.g. <c>BookingConfirmed</c>. Delivered later through the outbox.</summary>
public interface IDomainEvent
{
    DateTimeOffset OccurredAt { get; }
}
