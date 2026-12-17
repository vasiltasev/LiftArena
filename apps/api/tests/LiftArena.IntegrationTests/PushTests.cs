using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using LiftArena.Billing.Contracts;
using LiftArena.Notifications.Contracts;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.IntegrationTests;

/// <summary>#168: push messages go to the person's phones through Expo; dead tokens are switched off.</summary>
public sealed class PushTests(DatabaseFixture fixture) : IAsyncLifetime
{
    private readonly FakeExpo _expo = new();
    private readonly CheckInWorld _world = new(fixture);
    private WebApplicationFactory<Program> _api = null!;

    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _api = fixture.Api.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Push:Enabled", "true");
            builder.ConfigureTestServices(services => services.AddHttpClient<LiftArena.Notifications.Push.ExpoPushClient>().ConfigurePrimaryHttpMessageHandler(() => _expo));
        });
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => _api.DisposeAsync();

    private HttpClient Client(Guid userId)
    {
        var client = _api.CreateClient();
        client.DefaultRequestHeaders.Add(TestLogin.Header, userId.ToString());
        return client;
    }

    private async Task NotifyAsync(Guid gym, Guid member)
    {
        using var scope = _api.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gym);
        foreach (var handler in scope.ServiceProvider.GetServices<IDomainEventHandler<MemberPaymentFailed>>())
        {
            await handler.HandleAsync(new MemberPaymentFailed(Guid.CreateVersion7(), member, "Monthly", DateTimeOffset.UtcNow), Ct); // urgent: no quiet hours
        }
    }

    private async Task SendDueAsync()
    {
        using var scope = _api.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<INotificationsApi>().SendDueAsync(Ct);
    }

    private Task<string> PushStatusAsync(Guid userId) => TestData.ScalarAsync<string>(Admin,
        "SELECT d.status || ':' || coalesce(d.skip_reason, '') FROM notifications.notification_deliveries d JOIN notifications.notifications n ON n.id = d.notification_id WHERE n.user_id = $1 AND d.channel = 'Push' ORDER BY n.created_at DESC LIMIT 1", userId);

    [Fact]
    public async Task Pushes_reach_the_persons_phones_and_dead_tokens_are_switched_off()
    {
        var desk = await _world.DeskAsync(Ct);
        var me = Client(desk.MemberUserId);
        var good = $"ExponentPushToken[good-{Guid.NewGuid():N}]";
        var gone = $"ExponentPushToken[gone-{Guid.NewGuid():N}]";
        var first = await (await me.PostAsJsonAsync("/api/v1/me/push-devices", new { token = good, platform = "ios" }, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        var again = await (await me.PostAsJsonAsync("/api/v1/me/push-devices", new { token = good, platform = "ios" }, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        again.GetProperty("id").GetGuid().ShouldBe(first.GetProperty("id").GetGuid(), "the same phone registers once");
        (await me.PostAsJsonAsync("/api/v1/me/push-devices", new { token = gone, platform = "android" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await me.PostAsJsonAsync("/api/v1/me/push-devices", new { token = "not-a-token", platform = "ios" }, Ct)).ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");

        _expo.Dead.Add(gone);
        await NotifyAsync(desk.Gym, desk.MemberGymUserId);
        await SendDueAsync();

        _expo.Sent.Select(m => m.To).Order().ShouldBe(new[] { good, gone }.Order(), "one message per active phone");
        _expo.Sent.ShouldAllBe(m => m.Title == "Payment failed: Monthly");
        (await PushStatusAsync(desk.MemberUserId)).ShouldBe("Sent:");
        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM notifications.push_devices WHERE token = $1 AND disabled_at IS NOT NULL", gone)).ShouldBe(1, "Expo said the token is dead");

        // A receipt 15+ minutes later says the other one died too: switched off, so the next push has no phone.
        _expo.DeadReceipts = true;
        await TestData.ExecuteAsync(Admin, "UPDATE notifications.push_tickets SET created_at = now() - interval '20 minutes'");
        await SendDueAsync();
        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM notifications.push_devices WHERE token = $1 AND disabled_at IS NOT NULL", good)).ShouldBe(1);
        await NotifyAsync(desk.Gym, desk.MemberGymUserId);
        await SendDueAsync();
        (await PushStatusAsync(desk.MemberUserId)).ShouldBe("Skipped:NoDevice");
    }

    private sealed class FakeExpo : HttpMessageHandler
    {
        public ConcurrentBag<(string To, string Title)> Sent { get; } = [];

        public HashSet<string> Dead { get; } = [];

        public bool DeadReceipts { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken)).RootElement;
            string json;
            if (request.RequestUri!.AbsolutePath.EndsWith("/push/send", StringComparison.Ordinal))
            {
                var tickets = body.EnumerateArray().Select(m =>
                {
                    var to = m.GetProperty("to").GetString()!;
                    Sent.Add((to, m.GetProperty("title").GetString()!));
                    return Dead.Contains(to)
                        ? (object)new { status = "error", message = "gone", details = new { error = "DeviceNotRegistered" } }
                        : new { status = "ok", id = $"ticket-{Guid.NewGuid():N}" };
                });
                json = JsonSerializer.Serialize(new { data = tickets });
            }
            else
            {
                var receipts = body.GetProperty("ids").EnumerateArray().ToDictionary(
                    id => id.GetString()!,
                    _ => DeadReceipts ? (object)new { status = "error", details = new { error = "DeviceNotRegistered" } } : new { status = "ok" });
                json = JsonSerializer.Serialize(new { data = receipts });
            }

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }
}
