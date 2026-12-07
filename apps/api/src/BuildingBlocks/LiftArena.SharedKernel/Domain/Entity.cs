namespace LiftArena.SharedKernel.Domain;

/// <summary>
/// Base class for entities. IDs are UUID v7: not guessable, but time-ordered, so new rows land at the end of the
/// primary key index instead of at random places (faster inserts than random v4 GUIDs).
/// </summary>
public abstract class Entity
{
    private readonly List<IDomainEvent> _domainEvents = [];

    public Guid Id { get; protected init; } = Guid.CreateVersion7();

    // Audit columns on every table (docs/diagrams/erd.md → Conventions). Filled by AuditInterceptor on save, never by
    // handlers, so they can't be forgotten or faked.
    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>User who created the row; null for system work (jobs, seeding) and until login exists (#19).</summary>
    public Guid? CreatedBy { get; private set; }

    /// <summary>Events raised by this entity; saved to the outbox in the same transaction (see ADR 0004).</summary>
    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents.AsReadOnly();

    public void ClearDomainEvents() => _domainEvents.Clear();

    protected void Raise(IDomainEvent domainEvent) => _domainEvents.Add(domainEvent);
}
