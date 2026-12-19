using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using LiftArena.Notifications.Contracts;
using LiftArena.Notifications.Email.Sending;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace LiftArena.IntegrationTests;

/// <summary>
/// Email (#18) in the real host: an outbox event's handler sends through IEmailService, the delivery log stops
/// duplicates, failures are recorded and retried, and nothing is sent inside a request.
/// </summary>
[Collection(OutboxCollection.Name)]
public sealed class EmailTests(DatabaseFixture fixture) : IAsyncLifetime
{
    private readonly CapturingSender _sender = new();
    private WebApplicationFactory<Program> _api = null!;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        // The real API with a capturing email provider and a test subscriber to Tenancy's GymCreated event.
        _api = fixture.Api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(_sender);
            services.AddTransient<IEmailSender>(sp => sp.GetRequiredService<CapturingSender>());
            services.AddDomainEventHandler<GymCreated, SendTestEmailOnGymCreated>();
        }));
        _ = _api.Services;
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task An_outbox_event_sends_one_branded_email_even_when_delivered_twice()
    {
        var gymId = await TestData.CreateGymAsync(fixture.AdminConnectionString);
        var messageId = await InsertGymCreatedAsync(gymId);

        await DrainOutboxAsync();

        var email = _sender.Sent.Where(e => e.To == Address(gymId)).ShouldHaveSingleItem();
        email.Subject.ShouldBe("Потврдете ја вашата е-пошта");
        email.Html.ShouldContain("Test gym"); // the gym's name from Tenancy (ITenancyApi), in the header
        email.Text.ShouldContain("https://liftarena.app/confirm?token=");
        (await LogAsync(gymId)).ShouldBe(("Sent", 1, "capture"));

        // At-least-once delivery: the same outbox message handled again (as after a crash) must not email again.
        await TestData.ExecuteAsync(fixture.AdminConnectionString, "DELETE FROM tenancy.outbox_consumers WHERE message_id = $1", messageId);
        await TestData.ExecuteAsync(fixture.AdminConnectionString, "UPDATE tenancy.outbox_messages SET processed_at = NULL WHERE id = $1", messageId);
        await DrainOutboxAsync();

        _sender.Sent.Count(e => e.To == Address(gymId)).ShouldBe(1);
    }

    [Fact]
    public async Task A_provider_failure_is_recorded_and_the_retry_sends_it()
    {
        var gymId = await TestData.CreateGymAsync(fixture.AdminConnectionString);
        _sender.FailuresLeft = 1;

        await using (var scope = _api.Services.CreateAsyncScope())
        {
            var emails = scope.ServiceProvider.GetRequiredService<IEmailService>();
            await Should.ThrowAsync<EmailSendException>(() => emails.SendAsync(Request(gymId), Ct));
        }

        var failed = await LogAsync(gymId);
        failed.Status.ShouldBe("Failed");
        failed.Attempts.ShouldBe(1);

        await using (var scope = _api.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IEmailService>().SendAsync(Request(gymId), Ct);
        }

        (await LogAsync(gymId)).ShouldBe(("Sent", 2, "capture"));
    }

    [Fact]
    public async Task One_address_gets_at_most_five_account_emails_an_hour_whatever_IPs_asked()
    {
        var address = $"flood-{Guid.NewGuid():N}@example.com";
        EmailRequest Reset(int n) => new(address, null, "en", null, new ResetPasswordContent(new Uri($"https://liftarena.app/reset?token={n}"), TimeSpan.FromHours(1)), DedupeKey: $"flood:{address}:{n}");

        for (var n = 0; n < 7; n++)
        {
            await using var scope = _api.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IEmailService>().SendAsync(Reset(n), Ct);
        }

        _sender.Sent.Count(e => e.To == address).ShouldBe(5);
        (await TestData.ScalarAsync<long>(fixture.AdminConnectionString,
            "SELECT count(*) FROM notifications.email_messages WHERE to_address = $1 AND status = 'Skipped'", address)).ShouldBe(2, "kept with the reason, not retried");

        // Emails caused by the gym (a receipt, an invitation) aren't limited.
        await using (var scope = _api.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IEmailService>().SendAsync(
                new EmailRequest(address, null, "en", null, new StaffInvitationContent("Ana", GymRole.Trainer, new Uri("https://liftarena.app/i"), DateTimeOffset.UtcNow.AddDays(7)), DedupeKey: $"flood:{address}:invite"),
                Ct);
        }

        _sender.Sent.Count(e => e.To == address).ShouldBe(6);
    }

    [Fact]
    public async Task A_real_provider_never_gets_local_addresses_like_the_demo_accounts()
    {
        await using var brevo = _api.WithWebHostBuilder(b => b.UseSetting("Email:Provider", "Brevo").UseSetting("Email:Brevo:ApiKey", "test-key"));
        await using var scope = brevo.Services.CreateAsyncScope();
        var emails = scope.ServiceProvider.GetRequiredService<IEmailService>();
        var key = Guid.NewGuid().ToString("N");
        EmailRequest To(string address) => new(address, null, "en", null, new ConfirmEmailContent(new Uri("https://liftarena.app/confirm?token=x")), DedupeKey: $"{key}:{address}");

        await emails.SendAsync(To($"visitor-{key}@ironpeak.local"), Ct);
        await emails.SendAsync(To($"real-{key}@example.com"), Ct);

        _sender.Sent.Select(e => e.To).ShouldNotContain($"visitor-{key}@ironpeak.local");
        _sender.Sent.Select(e => e.To).ShouldContain($"real-{key}@example.com");
        (await TestData.ScalarAsync<string>(fixture.AdminConnectionString, "SELECT status FROM notifications.email_messages WHERE to_address = $1", $"visitor-{key}@ironpeak.local"))
            .ShouldBe("Skipped");
    }

    [Fact]
    public async Task Sending_inside_an_http_request_is_refused()
    {
        await using var scope = _api.Services.CreateAsyncScope();
        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext();

        try
        {
            var error = await Should.ThrowAsync<InvalidOperationException>(
                () => scope.ServiceProvider.GetRequiredService<IEmailService>().SendAsync(Request(Guid.CreateVersion7()), Ct));
            error.Message.ShouldContain("outbox");
            _sender.Sent.ShouldBeEmpty();
        }
        finally
        {
            accessor.HttpContext = null;
        }
    }

    [Fact]
    public async Task Development_previews_render_every_template()
    {
        using var client = fixture.Api.ClientFor(null);

        foreach (var template in new[] { "confirm-email", "reset-password", "account-exists", "staff-invitation", "receipt", "signed-waiver" })
        {
            var response = await client.GetAsync($"/dev/emails/{template}?lang=en", Ct);
            response.StatusCode.ShouldBe(HttpStatusCode.OK, template);
            (await response.Content.ReadAsStringAsync(Ct)).ShouldStartWith("<!DOCTYPE html>");
        }

        (await client.GetAsync("/dev/emails/nope", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Smtp_delivers_to_a_real_mailpit_with_the_attachment()
    {
        await using var mailpit = new ContainerBuilder("axllent/mailpit:v1.34.1")
            .WithPortBinding(1025, true)
            .WithPortBinding(8025, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(8025).ForPath("/livez")))
            .Build();
        await mailpit.StartAsync(Ct);

        var options = Options.Create(new EmailOptions
        {
            Smtp = new EmailOptions.SmtpSettings { Host = mailpit.Hostname, Port = mailpit.GetMappedPublicPort(1025) },
        });
        await new SmtpEmailSender(options).SendAsync(
            new OutgoingEmail(
                "no-reply@liftarena.local", "LiftArena", "ana@example.com", "Ana", "Your signed waiver", "<p>Hi</p>", "Hi",
                [new EmailAttachment("waiver.pdf", "application/pdf", "%PDF-1.7 test"u8.ToArray())]),
            Ct);

        using var http = new HttpClient { BaseAddress = new Uri($"http://{mailpit.Hostname}:{mailpit.GetMappedPublicPort(8025)}") };
        var inbox = await http.GetFromJsonAsync<MailpitMessages>("/api/v1/messages", Ct);
        var message = inbox!.Messages.ShouldHaveSingleItem();
        message.Subject.ShouldBe("Your signed waiver");
        message.Attachments.ShouldBe(1);
    }

    public async ValueTask DisposeAsync() => await _api.DisposeAsync();

    private static string Address(Guid gymId) => $"owner-{gymId:N}@example.com";

    private static EmailRequest Request(Guid gymId) => new(
        Address(gymId), "Ana", "en", gymId, new ConfirmEmailContent(new Uri("https://liftarena.app/confirm?token=x")), $"test:{gymId}");

    private async Task<Guid> InsertGymCreatedAsync(Guid gymId)
    {
        var messageId = Guid.CreateVersion7();
        await TestData.ExecuteAsync(
            fixture.AdminConnectionString,
            """
            INSERT INTO tenancy.outbox_messages (id, type, payload, tenant_gym_id, occurred_at, next_attempt_at, attempts)
            VALUES ($1, 'tenancy.gym_created', $2::jsonb, $3, now(), now(), 0)
            """,
            messageId,
            $$"""{"gymId":"{{gymId}}","slug":"test-{{gymId:N}}","name":"Test gym","occurredAt":"2026-12-07T10:00:00Z"}""",
            gymId);
        return messageId;
    }

    private async Task DrainOutboxAsync()
    {
        var outbox = _api.Services.GetRequiredService<OutboxProcessor>();
        while (await outbox.ProcessBatchAsync(Ct) > 0)
        {
        }
    }

    private async Task<(string Status, int Attempts, string? Provider)> LogAsync(Guid gymId)
    {
        await using var dataSource = NpgsqlDataSource.Create(fixture.AdminConnectionString);
        await using var command = dataSource.CreateCommand(
            "SELECT status, attempts, provider FROM notifications.email_messages WHERE tenant_gym_id = $1");
        command.Parameters.Add(new NpgsqlParameter { Value = gymId });
        await using var reader = await command.ExecuteReaderAsync(Ct);
        (await reader.ReadAsync(Ct)).ShouldBeTrue("no delivery log row");
        return (reader.GetString(0), reader.GetInt32(1), reader.IsDBNull(2) ? null : reader.GetString(2));
    }

    private sealed record MailpitMessages(List<MailpitMessage> Messages);

    private sealed record MailpitMessage(string Subject, int Attachments);
}

/// <summary>Stands in for Brevo / SMTP: remembers what would have been sent, can fail on demand.</summary>
internal sealed class CapturingSender : IEmailSender
{
    public ConcurrentQueue<OutgoingEmail> Sent { get; } = new();

    public int FailuresLeft { get; set; }

    public string Name => "capture";

    public Task<string?> SendAsync(OutgoingEmail email, CancellationToken cancellationToken)
    {
        if (FailuresLeft > 0)
        {
            FailuresLeft--;
            throw new EmailSendException("provider is down");
        }

        Sent.Enqueue(email);
        return Task.FromResult<string?>($"test-{Guid.NewGuid():N}");
    }
}

/// <summary>
/// What a real subscriber looks like (Identity will do this for registration in #19): react to the event, create the
/// secret link now (never stored in the outbox), send with a dedupe key per event.
/// </summary>
internal sealed class SendTestEmailOnGymCreated(IEmailService emails) : IDomainEventHandler<GymCreated>
{
    public Task HandleAsync(GymCreated domainEvent, CancellationToken cancellationToken) =>
        emails.SendAsync(
            new EmailRequest(
                $"owner-{domainEvent.GymId:N}@example.com",
                null,
                "mk",
                domainEvent.GymId,
                new ConfirmEmailContent(new Uri($"https://liftarena.app/confirm?token={Guid.NewGuid():N}")),
                DedupeKey: $"{domainEvent.GymId}:confirm"),
            cancellationToken);
}
