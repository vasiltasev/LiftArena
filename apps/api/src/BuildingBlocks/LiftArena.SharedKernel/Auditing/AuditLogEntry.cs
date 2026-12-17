using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.SharedKernel.Auditing;

/// <summary>
/// One important business action at a gym (CLAUDE.md Module 6, #182): who did what to which record, what it looked like
/// before and after, and why. Written explicitly by the endpoints that matter (refunds, price changes, ...), not for
/// every database change. Append-only: the app's database role may only INSERT and SELECT this table, so not even a bug
/// or a stolen app password can rewrite history.
/// </summary>
public sealed class AuditLogEntry : ITenantScoped
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public Guid GymId { get; init; }

    /// <summary>Where it happened, when the action belongs to one location (a check-in, a time entry). Null = gym-wide.</summary>
    public Guid? LocationId { get; init; }

    /// <summary>The signed-in person (null for background work).</summary>
    public Guid? ActorUserId { get; init; }

    /// <summary>The same person at this gym; the audit log's "who" filter and names use it.</summary>
    public Guid? ActorGymUserId { get; init; }

    /// <summary>The person the action concerns, when there is one (the member who got a refund).</summary>
    public Guid? SubjectGymUserId { get; init; }

    /// <summary>Stable name from <see cref="AuditActions"/>, e.g. "Payment.Refunded". Apps translate it.</summary>
    public required string Action { get; init; }

    public required string EntityType { get; init; }

    public Guid? EntityId { get; init; }

    /// <summary>The changed fields before and after, as JSON objects (jsonb). Null when there was nothing before (created).</summary>
    public string? Before { get; init; }

    public string? After { get; init; }

    public string? Reason { get; init; }

    public string? IpAddress { get; init; }

    public DateTimeOffset OccurredAt { get; init; }

    /// <summary>
    /// Gym-wide entries only Owners may read (money and staff roles). Managers see entries at their locations, gym-wide
    /// entries without this flag, and always their own actions.
    /// </summary>
    public bool OwnerOnly { get; init; }
}
