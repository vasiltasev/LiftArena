using System.Diagnostics;
using Hangfire;
using Hangfire.Server;
using LiftArena.SharedKernel.Observability;

namespace LiftArena.Host.Jobs;

/// <summary>
/// Counts every Hangfire job run by job and outcome, with its duration (#209). Recurring jobs are named by their
/// recurring ID ("analytics", "class-attendance"), so an alert can say "no successful run of X in 2 hours".
/// </summary>
public sealed class JobTelemetryFilter : IServerFilter
{
    private const string StartedKey = "liftarena.started";
    private static readonly JobTelemetryFilter Instance = new();
    private static readonly Lock Registering = new();

    private JobTelemetryFilter()
    {
    }

    /// <summary>
    /// Adds the filter to Hangfire's global filter list once. The list is global and every host's AddHangfire would add
    /// to it again, so in a process with several hosts (the test run starts many) each run would be counted per host.
    /// </summary>
    public static void Register()
    {
        lock (Registering)
        {
            if (!GlobalJobFilters.Filters.Any(filter => filter.Instance is JobTelemetryFilter))
            {
                GlobalJobFilters.Filters.Add(Instance);
            }
        }
    }

    public void OnPerforming(PerformingContext context) => context.Items[StartedKey] = Stopwatch.GetTimestamp();

    public void OnPerformed(PerformedContext context)
    {
        var started = context.Items.TryGetValue(StartedKey, out var value) && value is long timestamp ? timestamp : Stopwatch.GetTimestamp();
        AppMetrics.JobRan(NameOf(context), succeeded: context.Exception is null && !context.Canceled, Stopwatch.GetElapsedTime(started));
    }

    /// <summary>The recurring job's ID ("analytics"), else the job class. Counting must never break the job itself.</summary>
    private static string NameOf(PerformedContext context)
    {
        try
        {
            return context.GetJobParameter<string>("RecurringJobId") ?? context.BackgroundJob.Job.Type.Name;
        }
        catch (InvalidOperationException)
        {
            return context.BackgroundJob.Job.Type.Name;
        }
    }
}
