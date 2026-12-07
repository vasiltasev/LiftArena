namespace LiftArena.SharedKernel.Domain;

/// <summary>
/// Audit columns on every table (docs/diagrams/erd.md → Conventions), filled by AuditInterceptor on save, never by
/// handlers. Entities get them through <see cref="Entity"/>; link tables with composite keys derive from this directly.
/// </summary>
public abstract class Audited
{
    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>User who created the row; null for system work (jobs, seeding) and anonymous requests.</summary>
    public Guid? CreatedBy { get; private set; }
}
