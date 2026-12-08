using System.Collections.Concurrent;
using System.Diagnostics;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace LiftArena.IntegrationTests;

/// <summary>
/// The outbox and inbox (ADR 0004) against real Postgres, with a probe module in its own schema so no module's data is
/// involved: same transaction as the change, delivery with tenant + trace, retries with backoff, consumers not rerun,
/// SKIP LOCKED under parallel processors, duplicate inbox events ignored.
/// </summary>
public sealed class MessagingTests(DatabaseFixture fixture) : IAsyncLifetime, IDisposable
{
    private readonly MutableClock _clock = new(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
    private readonly HandlerLog _log = new();
    private readonly ActivityListener _listener = new()
    {
        ShouldListenTo = source => source.Name == MessagingTelemetry.Source.Name,
        Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
    };

    private ServiceProvider _services = null!;
    private NpgsqlDataSource _dataSource = null!;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        ActivitySource.AddActivityListener(_listener);
        _dataSource = NpgsqlDataSource.Create(fixture.AdminConnectionString);
        _services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build())
            .AddSingleton<TimeProvider>(_clock)
            .AddSingleton(_dataSource)
            .AddSingleton(_log)
            .AddModuleDbContext<MessagingProbeDbContext>(MessagingProbeDbContext.SchemaName)
            .AddMessaging()
            .Configure<MessagingOptions>(o => o.BatchSize = 5)
            .AddDomainEventHandler<OrderPlaced, RecordingHandler>()
            .AddDomainEventHandler<OrderPlaced, FlakyHandler>()
            .AddScoped<IInboxHandler, StripeProbeHandler>()
            .BuildServiceProvider();

        await using var db = NewContext();
        await db.Database.ExecuteSqlRawAsync($"DROP SCHEMA IF EXISTS {MessagingProbeDbContext.SchemaName} CASCADE", Ct);
        await db.Database.ExecuteSqlRawAsync(db.Database.GenerateCreateScript(), Ct);
    }

    [Fact]
    public async Task Saving_an_entity_writes_its_events_to_the_outbox_with_gym_and_trace()
    {
        var gymId = Guid.CreateVersion7();
        using var request = new Activity("request").Start();

        var order = ProbeOrder.Place(gymId, _clock.GetUtcNow());
        await using (var db = NewContext())
        {
            db.Orders.Add(order);
            await db.SaveChangesAsync(Ct);
        }

        var message = (await Outbox()).ShouldHaveSingleItem();
        message.Type.ShouldBe("probe.order_placed");
        message.Payload.ShouldContain(order.Id.ToString());
        message.TenantGymId.ShouldBe(gymId);
        message.TraceParent.ShouldBe(request.Id);
        order.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_rolled_back_transaction_leaves_no_outbox_message()
    {
        await using (var db = NewContext())
        {
            await using var transaction = await db.Database.BeginTransactionAsync(Ct);
            db.Orders.Add(ProbeOrder.Place(Guid.CreateVersion7(), _clock.GetUtcNow()));
            await db.SaveChangesAsync(Ct);
            await transaction.RollbackAsync(Ct);
        }

        (await Outbox()).ShouldBeEmpty();
        await using var check = NewContext();
        (await check.Orders.CountAsync(Ct)).ShouldBe(0);
    }

    [Fact]
    public async Task The_processor_delivers_with_the_events_gym_as_tenant_and_continues_the_trace()
    {
        var gymId = Guid.CreateVersion7();
        ActivityTraceId traceId;
        using (var request = new Activity("request").Start())
        {
            traceId = request.TraceId;
            await SaveOrderAsync(gymId);
        }

        await Processor().ProcessBatchAsync(Ct);

        var call = _log.Calls.Where(c => c.Handler == nameof(RecordingHandler)).ShouldHaveSingleItem();
        call.GymId.ShouldBe(gymId);
        call.TraceId.ShouldBe(traceId);
        (await Outbox()).ShouldHaveSingleItem().ProcessedAt.ShouldBe(_clock.GetUtcNow());
    }

    [Fact]
    public async Task A_failing_handler_is_retried_with_backoff_and_handlers_that_succeeded_are_not_run_again()
    {
        _log.FlakyFailuresLeft = 1;
        await SaveOrderAsync(Guid.CreateVersion7());

        await Processor().ProcessBatchAsync(Ct);
        var failed = (await Outbox()).ShouldHaveSingleItem();
        failed.ProcessedAt.ShouldBeNull();
        failed.Attempts.ShouldBe(1);
        failed.NextAttemptAt.ShouldBe(_clock.GetUtcNow() + TimeSpan.FromSeconds(30));
        failed.LastError!.ShouldContain("flaky");

        (await Processor().ProcessBatchAsync(Ct)).ShouldBe(0, "not due yet");

        _clock.Advance(TimeSpan.FromSeconds(31));
        await Processor().ProcessBatchAsync(Ct);

        (await Outbox()).ShouldHaveSingleItem().ProcessedAt.ShouldNotBeNull();
        _log.Calls.Count(c => c.Handler == nameof(RecordingHandler)).ShouldBe(1);
        _log.Calls.Count(c => c.Handler == nameof(FlakyHandler)).ShouldBe(1, "the failed attempt threw before recording");
    }

    [Fact]
    public async Task After_too_many_attempts_the_message_is_parked_as_failed()
    {
        _log.FlakyFailuresLeft = int.MaxValue;
        await SaveOrderAsync(Guid.CreateVersion7());

        for (var attempt = 0; attempt < 10; attempt++)
        {
            await Processor().ProcessBatchAsync(Ct);
            _clock.Advance(TimeSpan.FromHours(1));
        }

        var message = (await Outbox()).ShouldHaveSingleItem();
        message.Attempts.ShouldBe(10);
        message.FailedAt.ShouldNotBeNull();
        message.ProcessedAt.ShouldBeNull();
        (await Processor().ProcessBatchAsync(Ct)).ShouldBe(0);
    }

    [Fact]
    public async Task A_payload_that_cant_be_read_fails_on_its_own_and_the_rest_is_delivered()
    {
        await using (var db = NewContext())
        {
            db.Set<OutboxMessage>().Add(new OutboxMessage
            {
                Type = "probe.order_placed",
                Payload = """{"orderId": "not-a-guid"}""",
                OccurredAt = _clock.GetUtcNow().AddMinutes(-1), // first in line
                NextAttemptAt = _clock.GetUtcNow(),
            });
            await db.SaveChangesAsync(Ct);
        }

        var good = Guid.CreateVersion7();
        await SaveOrderAsync(good);

        await Processor().ProcessBatchAsync(Ct);

        var messages = await Outbox();
        var bad = messages.Single(m => m.Payload.Contains("not-a-guid", StringComparison.Ordinal));
        bad.ProcessedAt.ShouldBeNull();
        bad.Attempts.ShouldBe(1, "counted like any failure, so it is parked eventually");
        bad.NextAttemptAt.ShouldBe(_clock.GetUtcNow() + TimeSpan.FromSeconds(30));
        bad.LastError!.ShouldContain("can't be read");
        messages.Single(m => m != bad).ProcessedAt.ShouldNotBeNull();
        _log.Calls.ShouldContain(c => c.Handler == nameof(RecordingHandler));
    }

    [Fact]
    public async Task A_processor_that_dies_mid_batch_leaves_its_messages_leased_until_the_lease_runs_out()
    {
        await SaveOrderAsync(Guid.CreateVersion7());
        using var shutdown = new CancellationTokenSource();
        _log.ShutDownDuringRecording = shutdown;

        // The first handler succeeds, then the host shuts down before the message is finished.
        await Should.ThrowAsync<OperationCanceledException>(() => Processor().ProcessBatchAsync(shutdown.Token));

        var leased = (await Outbox()).ShouldHaveSingleItem();
        leased.ProcessedAt.ShouldBeNull();
        leased.Attempts.ShouldBe(1);
        (await Processor().ProcessBatchAsync(Ct)).ShouldBe(0, "still leased to the processor that died");

        _clock.Advance(new MessagingOptions().LeaseDuration);
        (await Processor().ProcessBatchAsync(Ct)).ShouldBe(1);

        (await Outbox()).ShouldHaveSingleItem().ProcessedAt.ShouldNotBeNull();
        _log.Calls.Count(c => c.Handler == nameof(RecordingHandler)).ShouldBe(1, "its success was saved before the shutdown");
    }

    [Fact]
    public async Task A_broken_module_does_not_stop_the_other_modules()
    {
        await SaveOrderAsync(Guid.CreateVersion7());
        IModuleDatabase[] modules = [new BrokenModuleDatabase(), .. _services.GetServices<IModuleDatabase>()];
        var processor = ActivatorUtilities.CreateInstance<OutboxProcessor>(_services, modules.AsEnumerable());
        var inbox = ActivatorUtilities.CreateInstance<InboxProcessor>(_services, modules.AsEnumerable());

        (await processor.ProcessBatchAsync(Ct)).ShouldBe(1);
        (await inbox.ProcessBatchAsync(Ct)).ShouldBe(0);

        (await Outbox()).ShouldHaveSingleItem().ProcessedAt.ShouldNotBeNull();
    }

    [Fact]
    public async Task Parallel_processors_deliver_every_message_exactly_once()
    {
        for (var i = 0; i < 40; i++)
        {
            await SaveOrderAsync(Guid.CreateVersion7());
        }

        // Four processors at once (like the API and a worker overlapping), small batches: SKIP LOCKED must keep them
        // from claiming the same rows.
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
        {
            while (await Processor().ProcessBatchAsync(Ct) > 0)
            {
            }
        }, Ct)));

        var delivered = _log.Calls.Where(c => c.Handler == nameof(RecordingHandler)).GroupBy(c => c.OrderId).ToList();
        delivered.Count.ShouldBe(40);
        delivered.ShouldAllBe(g => g.Count() == 1);
        (await Outbox()).ShouldAllBe(m => m.ProcessedAt != null);
    }

    [Fact]
    public async Task The_inbox_ignores_duplicate_deliveries_and_hands_each_event_to_its_handler_once()
    {
        await using (var db = NewContext())
        {
            (await db.StoreInboxMessageAsync("stripe", "evt_1", "invoice.paid", """{"id":"evt_1"}""", _clock.GetUtcNow(), Ct)).ShouldBeTrue();
            (await db.StoreInboxMessageAsync("stripe", "evt_1", "invoice.paid", """{"id":"evt_1"}""", _clock.GetUtcNow(), Ct)).ShouldBeFalse();
            (await db.StoreInboxMessageAsync("stripe", "evt_2", "customer.created", "{}", _clock.GetUtcNow(), Ct)).ShouldBeTrue();
        }

        await _services.GetRequiredService<InboxProcessor>().ProcessBatchAsync(Ct);

        _log.InboxEvents.ShouldBe(["evt_1"]); // customer.created has no handler: marked processed, not handled
        await using var check = NewContext();
        (await check.Set<InboxMessage>().ToListAsync(Ct)).ShouldAllBe(m => m.ProcessedAt != null);
    }

    public void Dispose()
    {
        _listener.Dispose();
        _services.Dispose();
        _dataSource.Dispose();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private OutboxProcessor Processor() => _services.GetRequiredService<OutboxProcessor>();

    private async Task SaveOrderAsync(Guid gymId)
    {
        await using var db = NewContext();
        db.Orders.Add(ProbeOrder.Place(gymId, _clock.GetUtcNow()));
        await db.SaveChangesAsync(Ct);
    }

    private async Task<List<OutboxMessage>> Outbox()
    {
        await using var db = NewContext();
        return await db.Set<OutboxMessage>().AsNoTracking().ToListAsync(Ct);
    }

    private MessagingProbeDbContext NewContext()
    {
        var scope = _services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<MessagingProbeDbContext>();
    }
}

[EventName("probe.order_placed")]
public sealed record OrderPlaced(Guid OrderId, DateTimeOffset OccurredAt) : IDomainEvent;

public sealed class ProbeOrder : Entity, ITenantScoped
{
    private ProbeOrder(Guid gymId) => GymId = gymId;

    public Guid GymId { get; private set; }

    public static ProbeOrder Place(Guid gymId, DateTimeOffset now)
    {
        var order = new ProbeOrder(gymId);
        order.Raise(new OrderPlaced(order.Id, now));
        return order;
    }
}

public sealed class MessagingProbeDbContext(DbContextOptions<MessagingProbeDbContext> options, ITenantContext tenant)
    : ModuleDbContext(options, tenant)
{
    public const string SchemaName = "messaging_probe";

    public DbSet<ProbeOrder> Orders => Set<ProbeOrder>();

    protected override string Schema => SchemaName;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<ProbeOrder>().ToTable("orders");
    }
}

public sealed record HandlerCall(string Handler, Guid OrderId, Guid? GymId, ActivityTraceId? TraceId);

/// <summary>What the handlers saw; one per test class instance (xUnit creates one per test).</summary>
public sealed class HandlerLog
{
    public ConcurrentQueue<HandlerCall> Calls { get; } = new();

    public ConcurrentQueue<string> InboxEvents { get; } = new();

    public int FlakyFailuresLeft { get; set; }

    /// <summary>Set to make RecordingHandler simulate the host shutting down right after it has done its work.</summary>
    public CancellationTokenSource? ShutDownDuringRecording { get; set; }
}

/// <summary>A module whose schema doesn't exist: every query against it fails.</summary>
public sealed class BrokenModuleDatabase : IModuleDatabase
{
    public string Schema => "missing_schema";

    public Type ContextType => typeof(MessagingProbeDbContext);

    public Task MigrateAsync(IServiceProvider services, CancellationToken cancellationToken) => Task.CompletedTask;
}

public sealed class RecordingHandler(HandlerLog log, ITenantContext tenant) : IDomainEventHandler<OrderPlaced>
{
    public Task HandleAsync(OrderPlaced domainEvent, CancellationToken cancellationToken)
    {
        log.Calls.Enqueue(new HandlerCall(nameof(RecordingHandler), domainEvent.OrderId, tenant.GymId, Activity.Current?.TraceId));
        if (log.ShutDownDuringRecording is { } shutdown)
        {
            log.ShutDownDuringRecording = null;
            shutdown.Cancel(); // the processor's next database call sees the cancelled token
        }

        return Task.CompletedTask;
    }
}

public sealed class FlakyHandler(HandlerLog log) : IDomainEventHandler<OrderPlaced>
{
    public Task HandleAsync(OrderPlaced domainEvent, CancellationToken cancellationToken)
    {
        if (log.FlakyFailuresLeft > 0)
        {
            log.FlakyFailuresLeft--;
            throw new InvalidOperationException("flaky provider is down");
        }

        log.Calls.Enqueue(new HandlerCall(nameof(FlakyHandler), domainEvent.OrderId, null, null));
        return Task.CompletedTask;
    }
}

public sealed class StripeProbeHandler(HandlerLog log) : IInboxHandler
{
    public string Source => "stripe";

    public bool Handles(string type) => type == "invoice.paid";

    public Task HandleAsync(InboxMessage message, CancellationToken cancellationToken)
    {
        log.InboxEvents.Enqueue(message.ExternalKey);
        return Task.CompletedTask;
    }
}
