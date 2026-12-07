namespace LiftArena.SharedKernel.Domain;

/// <summary>
/// Base class for entities. IDs are UUID v7: not guessable, but time-ordered, so new rows land at the end of the
/// primary key index instead of at random places (faster inserts than random v4 GUIDs).
/// </summary>
public abstract class Entity : Audited
{
    private readonly List<IDomainEvent> _domainEvents = [];

    public Guid Id { get; protected init; } = Guid.CreateVersion7();

    /// <summary>Events raised by this entity; saved to the outbox in the same transaction (see ADR 0004).</summary>
    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents.AsReadOnly();

    public void ClearDomainEvents() => _domainEvents.Clear();

    protected void Raise(IDomainEvent domainEvent) => _domainEvents.Add(domainEvent);
}
