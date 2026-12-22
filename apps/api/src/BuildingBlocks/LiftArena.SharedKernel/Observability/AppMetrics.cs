using System.Diagnostics.Metrics;

namespace LiftArena.SharedKernel.Observability;

/// <summary>
/// LiftArena's own metrics (#209), next to OpenTelemetry's request and HTTP client metrics. They exist so alerts have
/// something to fire on: messages that gave up, webhooks refused, background jobs that failed or stopped running. The
/// Host exports the meter (Observability); tags stay few and bounded (message type, source, job name), never IDs.
/// </summary>
public static class AppMetrics
{
    public const string MeterName = "LiftArena";

    private static readonly Meter Meter = new(MeterName);

    private static readonly Counter<long> Parked = Meter.CreateCounter<long>(
        "liftarena.messages.parked", unit: "{message}", description: "Outbox / inbox messages set aside after their last attempt failed");

    private static readonly Counter<long> WebhooksRejected = Meter.CreateCounter<long>(
        "liftarena.webhooks.rejected", unit: "{request}", description: "Incoming webhooks refused because their signature was missing or wrong");

    private static readonly Counter<long> JobRuns = Meter.CreateCounter<long>(
        "liftarena.jobs.runs", unit: "{run}", description: "Background job runs by job and outcome; no runs in a window = the job isn't running");

    private static readonly Histogram<double> JobDuration = Meter.CreateHistogram<double>(
        "liftarena.jobs.duration", unit: "s", description: "How long background job runs take");

    /// <summary>An outbox message (kind "outbox", its event type) or inbox message (kind "inbox", its source) gave up.</summary>
    public static void MessageParked(string kind, string what) =>
        Parked.Add(1, new KeyValuePair<string, object?>("kind", kind), new KeyValuePair<string, object?>("what", what));

    public static void WebhookRejected(string provider) =>
        WebhooksRejected.Add(1, new KeyValuePair<string, object?>("provider", provider));

    public static void JobRan(string job, bool succeeded, TimeSpan duration)
    {
        var tags = new[] { new KeyValuePair<string, object?>("job", job), new KeyValuePair<string, object?>("outcome", succeeded ? "succeeded" : "failed") };
        JobRuns.Add(1, tags);
        JobDuration.Record(duration.TotalSeconds, tags);
    }
}
