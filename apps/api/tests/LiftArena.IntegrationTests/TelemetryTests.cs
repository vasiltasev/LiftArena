using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net;
using System.Text;
using Hangfire;
using Hangfire.Common;
using Hangfire.Server;
using LiftArena.Host.Jobs;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Observability;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.IntegrationTests;

/// <summary>
/// The signals the alerts watch (#209): a message that gives up, a refused webhook and a background job run each show
/// up on LiftArena's meter. The meter is process-wide, so the checks look for this test's own tags and use "at least".
/// </summary>
[Collection(OutboxCollection.Name)]
public sealed class TelemetryTests(DatabaseFixture fixture) : IDisposable
{
    private readonly MeterListener _listener = new();
    private readonly ConcurrentBag<(string Instrument, Dictionary<string, object?> Tags)> _seen = [];

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    private void Listen()
    {
        _listener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == AppMetrics.MeterName)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        _listener.SetMeasurementEventCallback<long>((instrument, _, tags, _) => _seen.Add((instrument.Name, ToDictionary(tags))));
        _listener.SetMeasurementEventCallback<double>((instrument, _, tags, _) => _seen.Add((instrument.Name, ToDictionary(tags))));
        _listener.Start();
    }

    private static Dictionary<string, object?> ToDictionary(ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        var result = new Dictionary<string, object?>();
        foreach (var tag in tags)
        {
            result[tag.Key] = tag.Value;
        }

        return result;
    }

    private int Count(string instrument, string tag, string value) =>
        _seen.Count(m => m.Instrument == instrument && m.Tags.TryGetValue(tag, out var v) && Equals(v, value));

    [Fact]
    public async Task A_message_that_gives_up_is_counted_as_parked()
    {
        Listen();
        // One attempt left (10 allowed), and a payload that can't be read: this attempt fails and the message is parked.
        await TestData.ExecuteAsync(
            fixture.AdminConnectionString,
            """
            INSERT INTO tenancy.outbox_messages (id, type, payload, tenant_gym_id, occurred_at, next_attempt_at, attempts)
            VALUES ($1, 'tenancy.gym_created', '{"gymId": 5}'::jsonb, $2, now(), now(), 9)
            """,
            Guid.CreateVersion7(),
            Guid.CreateVersion7());

        var outbox = fixture.Api.Services.GetRequiredService<OutboxProcessor>();
        while (await outbox.ProcessBatchAsync(Ct) > 0)
        {
        }

        Count("liftarena.messages.parked", "what", "tenancy.gym_created").ShouldBeGreaterThanOrEqualTo(1);
    }

    [Fact]
    public async Task A_webhook_with_a_wrong_signature_is_counted_as_rejected()
    {
        Listen();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/stripe") { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
        request.Headers.Add("Stripe-Signature", "t=1,v1=forged");

        (await fixture.Api.CreateClient().SendAsync(request, Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        Count("liftarena.webhooks.rejected", "provider", "stripe").ShouldBeGreaterThanOrEqualTo(1);
    }

    [Fact]
    public void A_background_job_run_is_counted_once_with_its_outcome_and_duration()
    {
        Listen();
        // Registering again (every host's AddHangfire does) must not add a second copy, or each run would count twice.
        JobTelemetryFilter.Register();
        JobTelemetryFilter.Register();
        var filter = GlobalJobFilters.Filters.Single(f => f.Instance is JobTelemetryFilter).Instance.ShouldBeOfType<JobTelemetryFilter>();

        // The filter is driven the way Hangfire drives it, with a run that succeeds and one that throws. (Running real
        // jobs here isn't reliable: Hangfire keeps global state, and this test process starts many hosts.)
        var storage = fixture.Api.Services.GetRequiredService<JobStorage>();
        using var connection = storage.GetConnection();
        foreach (var exception in new[] { null, new InvalidOperationException("boom") })
        {
            var job = new BackgroundJob(Random.Shared.Next(100_000_000, int.MaxValue).ToString(System.Globalization.CultureInfo.InvariantCulture), Job.FromExpression<TelemetryProbeJob>(probe => probe.RunAsync()), DateTime.UtcNow);
            var perform = new PerformContext(storage, connection, job, new JobCancellationToken(false));
            filter.OnPerforming(new PerformingContext(perform));
            filter.OnPerformed(new PerformedContext(perform, result: null, canceled: false, exception));
        }

        var runs = _seen.Where(m => m.Instrument == "liftarena.jobs.runs" && Equals(m.Tags["job"], nameof(TelemetryProbeJob))).Select(m => (string)m.Tags["outcome"]!).ToList();
        runs.ShouldBe(["succeeded", "failed"], ignoreOrder: true);
        Count("liftarena.jobs.duration", "job", nameof(TelemetryProbeJob)).ShouldBe(2);
    }

    public void Dispose() => _listener.Dispose();
}

/// <summary>A background job that does nothing, run by <see cref="TelemetryTests"/>.</summary>
public sealed class TelemetryProbeJob
{
    public Task RunAsync() => Task.CompletedTask;
}
