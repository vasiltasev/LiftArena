using Hangfire;
using Hangfire.PostgreSql;
using LiftArena.Host.Platform;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Storage;
using LiftArena.SharedKernel.Persistence;
using LiftArena.Scheduling.Contracts;
using LiftArena.Tenancy.Contracts;
using Microsoft.Extensions.Options;
using Npgsql;

namespace LiftArena.Host.Jobs;

/// <summary>
/// Background work (ADR 0004, docs/architecture.md):
/// - the outbox and inbox are polled every few seconds by <see cref="MessagingBackgroundService"/> (API mode), because
///   a booking confirmation should go out within seconds and Hangfire's recurring jobs run at most once a minute;
/// - Hangfire runs scheduled and recurring jobs (reminders, session generation, cleanup) with Postgres storage, so jobs
///   survive restarts and several instances share them through database locks;
/// - worker mode runs all of it once and exits (<see cref="Worker.WorkerRunner"/>).
/// </summary>
public static class BackgroundWork
{
    public const string HangfireSchema = "hangfire";

    public static IServiceCollection AddBackgroundWork(this IServiceCollection services, HostMode mode, IConfiguration configuration)
    {
        services.AddMessaging();
        services.AddOptions<JobsOptions>().BindConfiguration(JobsOptions.Section);
        services.AddScoped<MessagingCleanupJob>();

        if (mode == HostMode.Migrate)
        {
            return services; // migrate mode only installs Hangfire's tables (HangfireInstaller), it runs no jobs
        }

        JobTelemetryFilter.Register();
        services.AddHangfire((sp, config) => config
            .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UsePostgreSqlStorage(
                storage => storage.UseConnectionFactory(new DataSourceConnectionFactory(sp)),
                new PostgreSqlStorageOptions
                {
                    SchemaName = HangfireSchema,
                    // The API's database role may not create tables; "--mode migrate" installs them (HangfireInstaller).
                    PrepareSchemaIfNecessary = false,
                }));

        if (mode == HostMode.Api && !HostModes.IsGeneratingOpenApiDocument)
        {
            if (configuration.GetValue(JobsOptions.Section + ":" + nameof(JobsOptions.ServerEnabled), true))
            {
                services.AddHangfireServer(o => o.ServerName = $"api:{Environment.MachineName}");
            }

            services.AddHostedService<MessagingBackgroundService>();
            services.AddHostedService<RecurringJobsRegistration>();
        }

        return services;
    }
}

public sealed class JobsOptions
{
    public const string Section = "Jobs";

    /// <summary>Whether the API runs a Hangfire server (tests turn it off and run jobs directly).</summary>
    public bool ServerEnabled { get; set; } = true;

    /// <summary>Worker mode stops by then at the latest, so a run never overlaps the next one (every 5 minutes).</summary>
    public TimeSpan WorkerMaxRuntime { get; set; } = TimeSpan.FromMinutes(4);
}

/// <summary>
/// Hangfire uses the app's one connection pool (and so the same credentials and settings) instead of its own. The pool
/// is looked up on first use, not when Hangfire is configured: mapping the dashboard already builds the storage, and the
/// build-time OpenAPI generation starts the app without any connection string.
/// </summary>
internal sealed class DataSourceConnectionFactory(IServiceProvider services) : IConnectionFactory
{
    public NpgsqlConnection GetOrCreateConnection() => services.GetRequiredService<NpgsqlDataSource>().CreateConnection();
}

/// <summary>
/// API mode: polls the outbox and inbox. Busy → next batch at once; idle → wait <see cref="MessagingOptions.PollInterval"/>.
/// A <c>BackgroundService</c> is a singleton, so it never holds a DbContext itself: the processors create a DI scope
/// per batch (IServiceScopeFactory), the same way a request gets its own scope.
/// </summary>
internal sealed partial class MessagingBackgroundService(
    OutboxProcessor outbox,
    InboxProcessor inbox,
    IOptions<MessagingOptions> options,
    ILogger<MessagingBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.PollingEnabled)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var handled = await outbox.ProcessBatchAsync(stoppingToken) + await inbox.ProcessBatchAsync(stoppingToken);
                if (handled > 0)
                {
                    continue;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // e.g. database briefly unreachable: log, wait, try again; never crash the API.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                LogPollFailed(ex);
            }

            await Task.Delay(options.Value.PollInterval, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Polling the outbox / inbox failed; trying again shortly")]
    private partial void LogPollFailed(Exception exception);
}

/// <summary>Every recurring job in one place. AddOrUpdate is idempotent, so each API start and worker run re-registers them.</summary>
public static class RecurringJobs
{
    public const string MessagingCleanup = "messaging-cleanup";

    public const string UploadsCleanup = "uploads-cleanup";

    public const string NotificationsCleanup = "notifications-cleanup";

    public const string SessionsCleanup = "sessions-cleanup";

    public const string NotificationDeliveries = "notification-deliveries";

    public const string TrialChecks = "trial-checks";
    public const string ClassSessions = "class-sessions";
    public const string ClassAttendance = "class-attendance";
    public const string FinishWorkouts = "finish-workouts";
    public const string Analytics = "analytics";

    public static void Register(IRecurringJobManager jobs)
    {
        ArgumentNullException.ThrowIfNull(jobs);

        // Hangfire stores the call (type + method), not a delegate; the CancellationToken argument is replaced by a
        // token that fires when the server shuts down.
        jobs.AddOrUpdate<MessagingCleanupJob>(MessagingCleanup, job => job.RunAsync(CancellationToken.None), Cron.Daily(3));
        jobs.AddOrUpdate<UploadsCleanupJob>(UploadsCleanup, job => job.RunAsync(CancellationToken.None), Cron.Hourly());
        jobs.AddOrUpdate<NotificationDeliveriesJob>(NotificationDeliveries, job => job.RunAsync(CancellationToken.None), Cron.Minutely());
        jobs.AddOrUpdate<NotificationsCleanupJob>(NotificationsCleanup, job => job.RunAsync(CancellationToken.None), Cron.Daily(3, 30));
        jobs.AddOrUpdate<SessionsCleanupJob>(SessionsCleanup, job => job.RunAsync(CancellationToken.None), Cron.Daily(3, 45));

        // 08:00 UTC = 09:00 / 10:00 in Skopje: reminders arrive in the morning.
        jobs.AddOrUpdate<TrialChecksJob>(TrialChecks, job => job.RunAsync(CancellationToken.None), Cron.Daily(8));

        // 02:00 UTC: sessions for day 28 exist long before members wake up and look.
        jobs.AddOrUpdate<ClassSessionsJob>(ClassSessions, job => job.RunAsync(CancellationToken.None), Cron.Daily(2));

        // Every 15 minutes: no-shows are known soon after a class ends (the worker runs it while the API sleeps).
        jobs.AddOrUpdate<ClassAttendanceJob>(ClassAttendance, job => job.RunAsync(CancellationToken.None), "*/15 * * * *");

        // Hourly: workouts nobody finished close at the end of their day in the gym's time zone (#183).
        jobs.AddOrUpdate<FinishWorkoutsJob>(FinishWorkouts, job => job.RunAsync(CancellationToken.None), Cron.Hourly());

        // Hourly: the owner dashboards' read model, today and yesterday in each gym's time zone (#189).
        jobs.AddOrUpdate<AnalyticsJob>(Analytics, job => job.RunAsync(CancellationToken.None), Cron.Hourly(20));
    }
}

/// <summary>
/// Registers the recurring jobs when the API starts, in the background: if the database isn't reachable yet (cold start,
/// failover), the API still starts and serves /health/live, and registration retries every 30 seconds until it works.
/// </summary>
internal sealed partial class RecurringJobsRegistration(IRecurringJobManager jobs, ILogger<RecurringJobsRegistration> logger)
    : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                RecurringJobs.Register(jobs);
                return;
            }
#pragma warning disable CA1031 // Never let job registration crash the API; retry instead.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                LogRegistrationFailed(ex, RetryDelay);
            }

            await Task.Delay(RetryDelay, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Registering recurring jobs failed (database not reachable?); retrying in {Delay}")]
    private partial void LogRegistrationFailed(Exception exception, TimeSpan delay);
}

/// <summary>Daily: deletes delivered outbox (7 days) and inbox (30 days) messages.</summary>
public sealed partial class MessagingCleanupJob(MessagingCleanup cleanup, ILogger<MessagingCleanupJob> logger)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var deleted = await cleanup.RunAsync(cancellationToken);
        LogDeleted(deleted);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Messaging cleanup deleted {Count} delivered messages")]
    private partial void LogDeleted(int count);
}

/// <summary>
/// Hourly: deletes uploads nobody confirmed within an hour (the app crashed between upload and confirm, or someone
/// requested links just to fill storage). Confirmed uploads are copied away and deleted at once (#79).
/// </summary>
public sealed partial class UploadsCleanupJob(IFileStorage files, TimeProvider clock, ILogger<UploadsCleanupJob> logger)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var deleted = await files.DeleteOlderThanAsync(FileContainers.Uploads, clock.GetUtcNow() - FileContainers.UploadsKeptFor, cancellationToken);
        LogDeleted(deleted);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Uploads cleanup deleted {Count} unconfirmed uploads")]
    private partial void LogDeleted(int count);
}

/// <summary>Daily (#38): trial reminders on days 10 and 13, and trials that ran out marked Suspended (Tenancy does the work).</summary>
public sealed class TrialChecksJob(ITenancyApi tenancy, LiftArena.Billing.Contracts.IBillingApi billing)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await tenancy.RunDailyTrialChecksAsync(cancellationToken);
        await billing.RunDailyNoticesAsync(cancellationToken); // #167: desk plans ending, grace periods ending
    }
}

/// <summary>Every 15 minutes: the minimum group size check (#49), then closes finished classes: no-shows and booking blocks (#125); expires unanswered appointment requests (#126).</summary>
public sealed class ClassAttendanceJob(ISchedulingApi scheduling)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await scheduling.CheckMinimumGroupSizesAsync(cancellationToken); // #49: decided a few hours before the start
        await scheduling.ExpireAppointmentRequestsAsync(cancellationToken); // #126: unanswered requests
        await scheduling.SendRemindersAsync(cancellationToken); // #167: 2 hours before
        await scheduling.CloseFinishedSessionsAsync(cancellationToken);
    }
}

/// <summary>Refreshes the analytics read model (#189).</summary>
public sealed class AnalyticsJob(LiftArena.Analytics.Contracts.IAnalyticsApi analytics)
{
    public Task RunAsync(CancellationToken cancellationToken) => analytics.RefreshAllAsync(cancellationToken);
}

/// <summary>Finishes workouts left open after their day (#183).</summary>
public sealed class FinishWorkoutsJob(LiftArena.Training.Contracts.ITrainingApi training)
{
    public Task RunAsync(CancellationToken cancellationToken) => training.FinishWorkoutsOfPastDaysAsync(cancellationToken);
}

/// <summary>Creates class sessions 4 weeks ahead from the schedules (#122).</summary>
public sealed class ClassSessionsJob(ISchedulingApi scheduling)
{
    public Task RunAsync(CancellationToken cancellationToken) => scheduling.CreateUpcomingSessionsAsync(cancellationToken);
}

/// <summary>
/// "--mode migrate": creates or upgrades Hangfire's tables in their own schema (Hangfire tracks its own version there,
/// so this is safe to repeat), then lets the app role use them. Hangfire uses serial IDs, so the app role also needs
/// its sequences.
/// </summary>
internal static class HangfireInstaller
{
    public static async Task InstallAsync(NpgsqlDataSource dataSource, CancellationToken cancellationToken)
    {
        await using (var connection = await dataSource.OpenConnectionAsync(cancellationToken))
        {
            PostgreSqlObjectsInstaller.Install(connection, BackgroundWork.HangfireSchema);
        }

        const string schema = BackgroundWork.HangfireSchema;
        await using var grant = dataSource.CreateCommand($"""
            GRANT USAGE ON SCHEMA {schema} TO {DatabaseRoles.App};
            GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA {schema} TO {DatabaseRoles.App};
            GRANT USAGE, SELECT, UPDATE ON ALL SEQUENCES IN SCHEMA {schema} TO {DatabaseRoles.App};
            """);
        await grant.ExecuteNonQueryAsync(cancellationToken);
    }
}

/// <summary>Daily: notifications older than 90 days go, with their deliveries (#164).</summary>
/// <summary>Expired refresh tokens and long-ended sessions (review item 10).</summary>
public sealed class SessionsCleanupJob(LiftArena.Identity.Contracts.IIdentityApi identity)
{
    public Task RunAsync(CancellationToken cancellationToken) => identity.CleanupAsync(cancellationToken);
}

public sealed class NotificationsCleanupJob(LiftArena.Notifications.Contracts.INotificationsApi notifications)
{
    public Task RunAsync(CancellationToken cancellationToken) => notifications.CleanupAsync(TimeSpan.FromDays(90), cancellationToken);
}

/// <summary>Every minute: email (and, with #168, push) deliveries that are due.</summary>
public sealed class NotificationDeliveriesJob(LiftArena.Notifications.Contracts.INotificationsApi notifications)
{
    public Task RunAsync(CancellationToken cancellationToken) => notifications.SendDueAsync(cancellationToken);
}
