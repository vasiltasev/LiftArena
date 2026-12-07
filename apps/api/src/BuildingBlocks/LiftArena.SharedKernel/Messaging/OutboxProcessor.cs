using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace LiftArena.SharedKernel.Messaging;

/// <summary>
/// Delivers outbox messages to their handlers (ADR 0004). Runs in the API (polling, see MessagingBackgroundService) and
/// in worker mode (drains everything, then exits). Both may run at the same time: rows are claimed with
/// <c>FOR UPDATE SKIP LOCKED</c>, so a message locked by one processor is skipped by the other instead of waited for or
/// handled twice.
/// </summary>
public sealed partial class OutboxProcessor(
    IServiceScopeFactory scopes,
    IEnumerable<IModuleDatabase> modules,
    EventTypeRegistry registry,
    TimeProvider clock,
    IOptions<MessagingOptions> options,
    ILogger<OutboxProcessor> logger)
{
    private static readonly ConcurrentDictionary<Type, Func<object, object, CancellationToken, Task>> Invokers = new();

    /// <summary>One batch from every module's outbox. Returns how many messages were attempted.</summary>
    public async Task<int> ProcessBatchAsync(CancellationToken cancellationToken)
    {
        var attempted = 0;
        foreach (var module in modules)
        {
            attempted += await ProcessModuleBatchAsync(module, cancellationToken);
        }

        return attempted;
    }

    private async Task<int> ProcessModuleBatchAsync(IModuleDatabase module, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = (DbContext)scope.ServiceProvider.GetRequiredService(module.ContextType);
        var settings = options.Value;
        var now = clock.GetUtcNow();

        // The lock lives as long as this transaction: claimed rows stay invisible to other processors until we commit
        // their new state. Handlers write through their own DbContexts and connections.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var messages = await db.Set<OutboxMessage>()
            .FromSqlRaw(
                MessagingSql.ClaimOutbox(module.Schema),
                new NpgsqlParameter("now", now),
                new NpgsqlParameter("limit", settings.BatchSize))
            .ToListAsync(cancellationToken);

        if (messages.Count == 0)
        {
            return 0;
        }

        var ids = messages.Select(m => m.Id).ToList();
        var done = (await db.Set<OutboxConsumer>().Where(c => ids.Contains(c.MessageId)).ToListAsync(cancellationToken))
            .ToLookup(c => c.MessageId, c => c.Consumer);

        foreach (var message in messages)
        {
            var failures = await DeliverAsync(db, message, done[message.Id].ToHashSet(StringComparer.Ordinal), cancellationToken);
            Record(message, failures, settings, clock.GetUtcNow());
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return messages.Count;
    }

    /// <summary>Runs every handler that hasn't handled this message yet. Returns the errors, empty when all succeeded.</summary>
    private async Task<List<string>> DeliverAsync(
        DbContext db, OutboxMessage message, HashSet<string> alreadyDone, CancellationToken cancellationToken)
    {
        var eventType = registry.Find(message.Type);
        if (eventType is null)
        {
            return [$"Unknown event type '{message.Type}' (no [EventName] with this name is registered)."];
        }

        var domainEvent = JsonSerializer.Deserialize(message.Payload, eventType, MessagingJson.Options)!;

        // Continue the trace of the request that raised the event, so the request and its side effects show up
        // together (e.g. in Application Insights), even when the handler runs minutes later in the worker.
        ActivityContext.TryParse(message.TraceParent, null, out var parent);
        using var activity = MessagingTelemetry.Source.StartActivity($"outbox {message.Type}", ActivityKind.Consumer, parent);
        activity?.SetTag("messaging.message.id", message.Id);

        // Each message gets a fresh scope with its gym as the tenant: handlers' DbContexts open their own connections,
        // and the tenant interceptor sets row-level security for that gym, exactly as in a request.
        await using var scope = scopes.CreateAsyncScope();
        if (message.TenantGymId is { } gymId)
        {
            scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gymId);
        }

        var handlers = scope.ServiceProvider.GetServices(typeof(IDomainEventHandler<>).MakeGenericType(eventType));
        var invoke = Invokers.GetOrAdd(eventType, CreateInvoker);
        var failures = new List<string>();

        foreach (var handler in handlers.OfType<object>())
        {
            var consumer = handler.GetType().FullName!;
            if (alreadyDone.Contains(consumer))
            {
                continue;
            }

            try
            {
                await invoke(handler, domainEvent, cancellationToken);
                db.Add(new OutboxConsumer { MessageId = message.Id, Consumer = consumer, ProcessedAt = clock.GetUtcNow() });
            }
#pragma warning disable CA1031 // A failing handler must not stop the others or the batch; the error is recorded and retried.
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
            {
                LogHandlerFailed(ex, consumer, message.Type, message.Id);
                activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
                failures.Add($"{consumer}: {ex.Message}");
            }
        }

        return failures;
    }

    private void Record(OutboxMessage message, List<string> failures, MessagingOptions settings, DateTimeOffset now)
    {
        if (failures.Count == 0)
        {
            message.ProcessedAt = now;
            message.LastError = null;
            return;
        }

        message.Attempts++;
        message.LastError = Truncate(string.Join(" | ", failures));

        if (message.Attempts >= settings.MaxAttempts)
        {
            message.FailedAt = now;
            LogGaveUp(message.Type, message.Id, message.Attempts);
        }
        else
        {
            message.NextAttemptAt = now + Backoff.For(message.Attempts);
        }
    }

    internal static string Truncate(string text) => text.Length <= 2000 ? text : text[..2000];

    private static Func<object, object, CancellationToken, Task> CreateInvoker(Type eventType) =>
        typeof(OutboxProcessor)
            .GetMethod(nameof(InvokeAsync), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(eventType)
            .CreateDelegate<Func<object, object, CancellationToken, Task>>();

    // Typed call through a cached delegate: reflection happens once per event type, not once per message.
    private static Task InvokeAsync<TEvent>(object handler, object domainEvent, CancellationToken cancellationToken)
        where TEvent : IDomainEvent =>
        ((IDomainEventHandler<TEvent>)handler).HandleAsync((TEvent)domainEvent, cancellationToken);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Outbox handler {Consumer} failed for {EventType} message {MessageId}; it will be retried")]
    private partial void LogHandlerFailed(Exception exception, string consumer, string eventType, Guid messageId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Gave up on {EventType} message {MessageId} after {Attempts} attempts")]
    private partial void LogGaveUp(string eventType, Guid messageId, int attempts);
}

/// <summary>Retry delays: 30 s, 1 min, 2 min, 4 min, ... capped at 1 hour. Spreads retries out while a provider is down.</summary>
public static class Backoff
{
    private static readonly TimeSpan First = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Max = TimeSpan.FromHours(1);

    public static TimeSpan For(int attempts)
    {
        var delay = First * Math.Pow(2, Math.Max(0, attempts - 1));
        return delay > Max ? Max : delay;
    }
}

public sealed class MessagingOptions
{
    public const string Section = "Messaging";

    /// <summary>Whether the API polls the outbox and inbox in the background (tests turn it off and call the processors).</summary>
    public bool PollingEnabled { get; set; } = true;

    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(2);

    public int BatchSize { get; set; } = 20;

    public int MaxAttempts { get; set; } = 10;
}

public static class MessagingTelemetry
{
    /// <summary>OpenTelemetry listens to this source (Host Observability), so outbox and inbox work appears in traces.</summary>
    public static readonly ActivitySource Source = new("LiftArena.Messaging");
}
