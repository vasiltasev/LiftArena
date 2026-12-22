using System.Diagnostics;
using LiftArena.SharedKernel.Observability;
using LiftArena.SharedKernel.Persistence;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;

namespace LiftArena.SharedKernel.Messaging;

/// <summary>
/// Handles incoming events of one source (e.g. Billing handles "stripe" events). Exactly one handler per source and
/// type; events nobody handles are marked processed (Stripe sends many types we don't need). Runs at least once per
/// event, so it must be safe to repeat.
/// </summary>
public interface IInboxHandler
{
    string Source { get; }

    bool Handles(string type);

    Task HandleAsync(InboxMessage message, CancellationToken cancellationToken);
}

public static class InboxStore
{
    /// <summary>
    /// Stores an incoming event in the module's inbox. Returns false when it was already there: senders deliver the same
    /// event more than once, and the unique (source, external_key) index turns repeats into no-ops.
    /// </summary>
    public static async Task<bool> StoreInboxMessageAsync(
        this DbContext db,
        string source,
        string externalKey,
        string type,
        string payload,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var schema = db.Model.FindEntityType(typeof(InboxMessage))!.GetSchema();

        var inserted = await db.Database.ExecuteSqlRawAsync(
            MessagingSql.StoreInbox(schema!),
            [
                new NpgsqlParameter("id", Guid.CreateVersion7()),
                new NpgsqlParameter("source", source),
                new NpgsqlParameter("key", externalKey),
                new NpgsqlParameter("type", type),
                new NpgsqlParameter("payload", NpgsqlDbType.Jsonb) { Value = payload },
                new NpgsqlParameter("now", now),
            ],
            cancellationToken);

        return inserted == 1;
    }
}

/// <summary>
/// Handles stored inbox messages, with the same short claim transaction, lease, retries, backoff and module isolation
/// as <see cref="OutboxProcessor"/>.
/// </summary>
public sealed partial class InboxProcessor(
    IServiceScopeFactory scopes,
    IEnumerable<IModuleDatabase> modules,
    TimeProvider clock,
    IOptions<MessagingOptions> options,
    ILogger<InboxProcessor> logger)
{
    public async Task<int> ProcessBatchAsync(CancellationToken cancellationToken)
    {
        var attempted = 0;
        foreach (var module in modules)
        {
            try
            {
                attempted += await ProcessModuleBatchAsync(module, cancellationToken);
            }
#pragma warning disable CA1031 // One module's failure must not stop the others; it is logged and retried next round.
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
            {
                LogModuleFailed(ex, module.Schema);
            }
        }

        return attempted;
    }

    private async Task<int> ProcessModuleBatchAsync(IModuleDatabase module, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = (DbContext)scope.ServiceProvider.GetRequiredService(module.ContextType);
        var settings = options.Value;

        // Short claim transaction: lock, count the attempt, lease (see OutboxProcessor).
        List<InboxMessage> messages;
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            var claimedAt = clock.GetUtcNow();
            messages = await db.Set<InboxMessage>()
                .FromSqlRaw(
                    MessagingSql.ClaimInbox(module.Schema),
                    new NpgsqlParameter("now", claimedAt),
                    new NpgsqlParameter("limit", settings.BatchSize))
                .ToListAsync(cancellationToken);

            foreach (var message in messages)
            {
                message.Attempts++;
                message.NextAttemptAt = claimedAt + settings.LeaseDuration;
            }

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        foreach (var message in messages)
        {
            var error = await HandleAsync(message, cancellationToken);
            var now = clock.GetUtcNow();

            if (error is null)
            {
                message.ProcessedAt = now;
                message.LastError = null;
            }
            else
            {
                message.LastError = OutboxProcessor.Truncate(error);
                if (message.Attempts >= settings.MaxAttempts)
                {
                    message.FailedAt = now;
                    LogGaveUp(message.Source, message.Type, message.ExternalKey, message.Attempts);
                    AppMetrics.MessageParked("inbox", message.Source);
                }
                else
                {
                    message.NextAttemptAt = now + Backoff.For(message.Attempts);
                }
            }

            // One short transaction per message. Not cancellable: the work is done, only its result is being written.
            await db.SaveChangesAsync(CancellationToken.None);
            cancellationToken.ThrowIfCancellationRequested();
        }

        return messages.Count;
    }

    private async Task<string?> HandleAsync(InboxMessage message, CancellationToken cancellationToken)
    {
        using var activity = MessagingTelemetry.Source.StartActivity($"inbox {message.Source} {message.Type}", ActivityKind.Consumer);
        await using var scope = scopes.CreateAsyncScope();

        var handlers = scope.ServiceProvider.GetServices<IInboxHandler>()
            .Where(h => h.Source == message.Source && h.Handles(message.Type))
            .ToList();

        switch (handlers.Count)
        {
            case 0:
                LogIgnored(message.Source, message.Type);
                return null;
            case > 1:
                return $"{handlers.Count} handlers registered for {message.Source} '{message.Type}'; exactly one is allowed.";
        }

        try
        {
            await handlers[0].HandleAsync(message, cancellationToken);
            return null;
        }
#pragma warning disable CA1031 // A failing event must not stop the batch; the error is recorded and retried.
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            LogFailed(ex, message.Source, message.Type, message.ExternalKey);
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            return ex.Message;
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "No inbox handler for {Source} '{Type}'; marked processed")]
    private partial void LogIgnored(string source, string type);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Inbox handler failed for {Source} '{Type}' ({ExternalKey}); it will be retried")]
    private partial void LogFailed(Exception exception, string source, string type, string externalKey);

    [LoggerMessage(Level = LogLevel.Error, Message = "Gave up on inbox {Source} '{Type}' ({ExternalKey}) after {Attempts} attempts")]
    private partial void LogGaveUp(string source, string type, string externalKey, int attempts);

    [LoggerMessage(Level = LogLevel.Error, Message = "Inbox processing failed for module schema {Schema}; other modules continue")]
    private partial void LogModuleFailed(Exception exception, string schema);
}

/// <summary>Deletes delivered messages after a while, so the tables stay small. Run daily by a Hangfire job.</summary>
public sealed class MessagingCleanup(IServiceScopeFactory scopes, IEnumerable<IModuleDatabase> modules, TimeProvider clock)
{
    public static readonly TimeSpan KeepOutbox = TimeSpan.FromDays(7);

    /// <summary>Stripe retries a webhook for up to 3 days; 30 days of inbox history also helps when investigating.</summary>
    public static readonly TimeSpan KeepInbox = TimeSpan.FromDays(30);

    /// <summary>
    /// Failed (parked) messages are kept long enough to notice (alert) and retry them, then deleted so the tables don't
    /// grow forever (review item 10).
    /// </summary>
    public static readonly TimeSpan KeepFailed = TimeSpan.FromDays(90);

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var deleted = 0;

        foreach (var module in modules)
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = (DbContext)scope.ServiceProvider.GetRequiredService(module.ContextType);

            // outbox_consumers rows go with their message (ON DELETE CASCADE).
            deleted += await db.Database.ExecuteSqlRawAsync(
                MessagingSql.DeleteProcessedOutbox(module.Schema),
                [new NpgsqlParameter("before", now - KeepOutbox)],
                cancellationToken);
            deleted += await db.Database.ExecuteSqlRawAsync(
                MessagingSql.DeleteProcessedInbox(module.Schema),
                [new NpgsqlParameter("before", now - KeepInbox)],
                cancellationToken);
            deleted += await db.Database.ExecuteSqlRawAsync(
                MessagingSql.DeleteOldFailedOutbox(module.Schema), [new NpgsqlParameter("before", now - KeepFailed)], cancellationToken);
            deleted += await db.Database.ExecuteSqlRawAsync(
                MessagingSql.DeleteOldFailedInbox(module.Schema), [new NpgsqlParameter("before", now - KeepFailed)], cancellationToken);
            deleted += await db.Database.ExecuteSqlRawAsync(
                MessagingSql.DeleteOldIdempotencyKeys(module.Schema),
                [new NpgsqlParameter("before", now - Web.Idempotency.KeptFor)],
                cancellationToken);
        }

        return deleted;
    }

    /// <summary>Failed outbox and inbox messages per module schema (for the platform admin and alerts).</summary>
    public async Task<IReadOnlyDictionary<string, int>> CountFailedAsync(CancellationToken cancellationToken)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var module in modules)
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = (DbContext)scope.ServiceProvider.GetRequiredService(module.ContextType);
            var outbox = await db.Database.SqlQueryRaw<int>(MessagingSql.CountFailedOutbox(module.Schema)).SingleAsync(cancellationToken);
            var inbox = await db.Database.SqlQueryRaw<int>(MessagingSql.CountFailedInbox(module.Schema)).SingleAsync(cancellationToken);
            counts[module.Schema] = outbox + inbox;
        }

        return counts;
    }

    /// <summary>Gives every failed message a new set of attempts; returns how many.</summary>
    public async Task<int> RetryFailedAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var retried = 0;
        foreach (var module in modules)
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = (DbContext)scope.ServiceProvider.GetRequiredService(module.ContextType);
            retried += await db.Database.ExecuteSqlRawAsync(MessagingSql.RetryFailedOutbox(module.Schema), [new NpgsqlParameter("now", now)], cancellationToken);
            retried += await db.Database.ExecuteSqlRawAsync(MessagingSql.RetryFailedInbox(module.Schema), [new NpgsqlParameter("now", now)], cancellationToken);
        }

        return retried;
    }
}

public static class MessagingRegistration
{
    /// <summary>Outbox and inbox processing for every registered module (the host calls this once).</summary>
    public static IServiceCollection AddMessaging(this IServiceCollection services)
    {
        services.AddOptions<MessagingOptions>().BindConfiguration(MessagingOptions.Section);
        services.AddSingleton<OutboxProcessor>();
        services.AddSingleton<InboxProcessor>();
        services.AddSingleton<MessagingCleanup>();
        services.TryAddSingleton<EventTypeRegistry>();
        return services;
    }
}
