using Hangfire;
using LiftArena.Host.Jobs;
using LiftArena.SharedKernel.Messaging;
using Microsoft.Extensions.Options;

namespace LiftArena.Host.Worker;

/// <summary>
/// Worker mode: runs background work that is due and exits, so it can run on a schedule (Container Apps Job, every 5
/// minutes) while the API is scaled to zero. Order: drain the outbox, drain the inbox, then let Hangfire run every job
/// that is due (recurring and scheduled). Stops when nothing is left, or at <see cref="JobsOptions.WorkerMaxRuntime"/>.
/// If the API is awake at the same time, both share the work safely (SKIP LOCKED, Hangfire's database locks).
/// </summary>
public sealed partial class WorkerRunner(
    OutboxProcessor outbox,
    InboxProcessor inbox,
    IServiceProvider services,
    TimeProvider clock,
    IOptions<JobsOptions> options,
    ILogger<WorkerRunner> logger)
{
    /// <summary>Gives Hangfire's schedulers time to enqueue due recurring and scheduled jobs before "nothing left" counts.</summary>
    private static readonly TimeSpan SchedulerGrace = TimeSpan.FromSeconds(3);

    public async Task<int> RunDueWorkAsync(CancellationToken cancellationToken)
    {
        var deadline = clock.GetUtcNow() + options.Value.WorkerMaxRuntime;

        var outboxCount = await DrainAsync(outbox.ProcessBatchAsync, deadline, cancellationToken);
        var inboxCount = await DrainAsync(inbox.ProcessBatchAsync, deadline, cancellationToken);
        LogMessages(outboxCount, inboxCount);

        RecurringJobs.Register(services.GetRequiredService<IRecurringJobManager>());
        await RunDueJobsAsync(deadline, cancellationToken);

        LogDone();
        return 0;
    }

    private async Task<int> DrainAsync(Func<CancellationToken, Task<int>> batch, DateTimeOffset deadline, CancellationToken cancellationToken)
    {
        var total = 0;
        while (clock.GetUtcNow() < deadline)
        {
            var count = await batch(cancellationToken);
            if (count == 0)
            {
                break;
            }

            total += count;
        }

        return total;
    }

    private async Task RunDueJobsAsync(DateTimeOffset deadline, CancellationToken cancellationToken)
    {
        // Resolving JobStorage from DI also applies AddHangfire's configuration, including the job activator that
        // creates jobs from this app's DI container, so jobs get their dependencies exactly as on the API's server.
        var storage = services.GetRequiredService<JobStorage>();

        // A short-lived Hangfire server. Polling every second instead of the default 15 s, because it lives briefly.
        using var server = new BackgroundJobServer(
            new BackgroundJobServerOptions
            {
                ServerName = $"worker:{Environment.MachineName}",
                WorkerCount = 2,
                SchedulePollingInterval = TimeSpan.FromSeconds(1),
                // This app's activator (DI), not Hangfire's global one: that belongs to whichever host configured Hangfire
                // last, which in a process with several hosts (the test run) may already be disposed.
                Activator = services.GetRequiredService<JobActivator>(),
            },
            storage);

        var started = clock.GetUtcNow();
        var monitoring = storage.GetMonitoringApi();

        while (clock.GetUtcNow() < deadline && !cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(1), clock, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

            var statistics = monitoring.GetStatistics();
            var idle = statistics.Enqueued == 0 && statistics.Processing == 0;
            if (idle && clock.GetUtcNow() - started >= SchedulerGrace)
            {
                break;
            }
        }

        server.SendStop();
        await server.WaitForShutdownAsync(cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Worker mode: delivered {Outbox} outbox and {Inbox} inbox messages")]
    private partial void LogMessages(int outbox, int inbox);

    [LoggerMessage(Level = LogLevel.Information, Message = "Worker mode: all due work done")]
    private partial void LogDone();
}

public static class WorkerRegistration
{
    public static IServiceCollection AddWorker(this IServiceCollection services) =>
        services.AddSingleton<WorkerRunner>();
}
