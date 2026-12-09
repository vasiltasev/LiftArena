using LiftArena.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.SharedKernel.Messaging;

/// <summary>
/// An event waiting to be delivered (transactional outbox, ADR 0004). Every module has its own outbox_messages table
/// in its own schema, written by its own DbContext in the same transaction as the change that raised the event.
/// Not tenant-isolated: the dispatcher reads all gyms' messages, then runs each handler as the message's gym.
/// </summary>
public sealed class OutboxMessage : INotTenantScoped
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <summary>Stable event name from [EventName].</summary>
    public required string Type { get; init; }

    /// <summary>The event as JSON (jsonb).</summary>
    public required string Payload { get; init; }

    /// <summary>
    /// The gym the event belongs to; handlers run with it as the tenant. Deliberately not called gym_id: that name
    /// marks tenant tables with row-level security, and this table must stay readable across gyms.
    /// </summary>
    public Guid? TenantGymId { get; init; }

    /// <summary>W3C traceparent of the request that raised the event, so its trace continues into the handlers.</summary>
    public string? TraceParent { get; init; }

    public DateTimeOffset OccurredAt { get; init; }

    public DateTimeOffset NextAttemptAt { get; set; }

    public int Attempts { get; set; }

    public string? LastError { get; set; }

    public DateTimeOffset? ProcessedAt { get; set; }

    /// <summary>Gave up after too many attempts; left for a person to look at.</summary>
    public DateTimeOffset? FailedAt { get; set; }
}

/// <summary>
/// Which handlers already handled a message. If one of three handlers fails, the retry runs only that one, so the
/// other two don't, say, send their email twice.
/// </summary>
public sealed class OutboxConsumer : INotTenantScoped
{
    public Guid MessageId { get; init; }

    public required string Consumer { get; init; }

    public DateTimeOffset ProcessedAt { get; init; }
}

/// <summary>
/// An incoming event from an outside system (Stripe webhooks first), stored before it is handled (ADR 0004). The
/// endpoint only stores it and answers 200; a processor handles it in the background. Unique (source, external_id),
/// so a duplicate delivery is ignored.
/// </summary>
public sealed class InboxMessage : INotTenantScoped
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <summary>Who sent it, e.g. "stripe".</summary>
    public required string Source { get; init; }

    /// <summary>The sender's event ID, e.g. Stripe's "evt_..."; text, so not an *_id uuid column.</summary>
    public required string ExternalKey { get; init; }

    public required string Type { get; init; }

    public required string Payload { get; init; }

    public DateTimeOffset ReceivedAt { get; init; }

    public DateTimeOffset NextAttemptAt { get; set; }

    public int Attempts { get; set; }

    public string? LastError { get; set; }

    public DateTimeOffset? ProcessedAt { get; set; }

    public DateTimeOffset? FailedAt { get; set; }
}

internal static class MessagingModel
{
    /// <summary>Adds the three tables to a module's model (called by ModuleDbContext, so every module has them).</summary>
    public static void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Web.IdempotencyRecord>(record =>
        {
            record.ToTable("idempotency_keys");
            record.HasKey(r => new { r.UserId, r.Endpoint, r.Key });
            record.Property(r => r.Endpoint).HasMaxLength(300);
            record.Property(r => r.Key).HasMaxLength(100);
            record.Property(r => r.RequestHash).HasMaxLength(64);
            record.Property(r => r.ResponseBody); // text, not jsonb: a replay must return exactly the bytes of the first answer
            record.Property(r => r.Location).HasMaxLength(500);
            record.HasIndex(r => r.StartedAt); // the daily cleanup
        });

        modelBuilder.Entity<OutboxMessage>(outbox =>
        {
            outbox.ToTable("outbox_messages");
            outbox.HasKey(m => m.Id);
            outbox.Property(m => m.Id).ValueGeneratedNever();
            outbox.Property(m => m.Type).HasMaxLength(200);
            outbox.Property(m => m.Payload).HasColumnType("jsonb");
            outbox.Property(m => m.TraceParent).HasMaxLength(100);
            outbox.Property(m => m.LastError).HasMaxLength(2000);

            // The dispatcher's query: pending messages that are due, oldest first. Partial index stays small because
            // processed rows drop out of it.
            outbox.HasIndex(m => m.NextAttemptAt).HasFilter("processed_at IS NULL AND failed_at IS NULL");
        });

        modelBuilder.Entity<OutboxConsumer>(consumer =>
        {
            consumer.ToTable("outbox_consumers");
            consumer.HasKey(c => new { c.MessageId, c.Consumer });
            consumer.Property(c => c.Consumer).HasMaxLength(300);
            consumer.HasOne<OutboxMessage>().WithMany().HasForeignKey(c => c.MessageId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<InboxMessage>(inbox =>
        {
            inbox.ToTable("inbox_messages");
            inbox.HasKey(m => m.Id);
            inbox.Property(m => m.Id).ValueGeneratedNever();
            inbox.Property(m => m.Source).HasMaxLength(50);
            inbox.Property(m => m.ExternalKey).HasMaxLength(200);
            inbox.Property(m => m.Type).HasMaxLength(200);
            inbox.Property(m => m.Payload).HasColumnType("jsonb");
            inbox.Property(m => m.LastError).HasMaxLength(2000);
            inbox.HasIndex(m => new { m.Source, m.ExternalKey }).IsUnique();
            inbox.HasIndex(m => m.NextAttemptAt).HasFilter("processed_at IS NULL AND failed_at IS NULL");
        });
    }
}
