namespace LiftArena.Host.Worker;

/// <summary>
/// Worker mode: runs background work that is due (outbox, reminders, no-shows, ...) and exits, so it can run on a
/// schedule while the API is scaled to zero. Jobs are registered here when Hangfire is added (#17).
/// </summary>
public sealed partial class WorkerRunner(ILogger<WorkerRunner> logger)
{
    public Task<int> RunDueWorkAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LogNoJobsYet();
        return Task.FromResult(0);
    }

    // Source-generated logging: no string formatting or boxing unless the level is enabled.
    [LoggerMessage(Level = LogLevel.Information, Message = "Worker mode: no background jobs are registered yet")]
    private partial void LogNoJobsYet();
}

public static class WorkerRegistration
{
    public static IServiceCollection AddWorker(this IServiceCollection services) =>
        services.AddSingleton<WorkerRunner>();
}
