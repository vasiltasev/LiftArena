using System.Diagnostics;
using System.Text.Json;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace LiftArena.SharedKernel.Messaging;

/// <summary>
/// The "transactional" in transactional outbox (ADR 0004). Just before SaveChanges, every event that tracked entities
/// raised becomes an <see cref="OutboxMessage"/> row in the same DbContext, so it is written by the same SaveChanges,
/// in the same database transaction as the business change: both are committed, or neither is. A rolled-back booking
/// can never send a confirmation, and a committed one can never lose it.
/// </summary>
internal sealed class OutboxInterceptor(TimeProvider clock, ITenantContext tenant) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        WriteOutbox(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        WriteOutbox(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private void WriteOutbox(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        var raisers = context.ChangeTracker.Entries<Entity>()
            .Where(e => e.Entity.DomainEvents.Count > 0)
            .Select(e => e.Entity)
            .ToList();

        var now = clock.GetUtcNow();
        var traceParent = Activity.Current?.Id; // W3C format: 00-<trace id>-<span id>-<flags>

        foreach (var entity in raisers)
        {
            // A tenant row knows its gym; otherwise use the request's gym (null for platform-level events).
            var gymId = entity is ITenantScoped scoped ? scoped.GymId : tenant.GymId;

            foreach (var domainEvent in entity.DomainEvents)
            {
                var type = domainEvent.GetType();
                context.Add(new OutboxMessage
                {
                    Type = EventTypeRegistry.NameOf(type),
                    Payload = JsonSerializer.Serialize(domainEvent, type, MessagingJson.Options),
                    TenantGymId = gymId,
                    TraceParent = traceParent,
                    OccurredAt = domainEvent.OccurredAt,
                    NextAttemptAt = now,
                });
            }

            // Cleared now: if SaveChanges fails and is retried, the events aren't written twice.
            entity.ClearDomainEvents();
        }
    }
}

internal static class MessagingJson
{
    /// <summary>camelCase, enums as strings: the same rules as the API, so payloads are readable in SQL too.</summary>
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };
}
