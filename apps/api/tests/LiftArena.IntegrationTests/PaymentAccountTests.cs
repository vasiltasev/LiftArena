using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using LiftArena.Billing.Payments.Stripe;
using LiftArena.SharedKernel.Messaging;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Stripe;

namespace LiftArena.IntegrationTests;

/// <summary>#34: connecting the gym's Stripe account, and webhooks signed like Stripe signs them. No call reaches Stripe.</summary>
[Collection(OutboxCollection.Name)]
public sealed class PaymentAccountTests(DatabaseFixture fixture) : IAsyncLifetime
{
    private const string WebhookSecret = "whsec_test_secret_for_integration_tests";
    private readonly FakeStripe _stripe = new();
    private WebApplicationFactory<Program> _api = null!;

    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _api = fixture.Api.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Stripe:SecretKey", "sk_test_fake");
            builder.UseSetting("Stripe:WebhookSecrets:0", "whsec_some_other_endpoint");
            builder.UseSetting("Stripe:WebhookSecrets:1", WebhookSecret);
            builder.ConfigureTestServices(services => services.AddSingleton<IStripeGateway>(_stripe));
        });
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => _api.DisposeAsync();

    [Fact]
    public async Task The_owner_connects_once_gets_a_fresh_onboarding_link_each_time_and_the_webhook_makes_it_ready()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var owner = Client((await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"])).UserId);

        var before = await owner.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/payments/account", Ct);
        before.GetProperty("status").GetString().ShouldBe("NotConnected");
        before.GetProperty("stripeConfigured").GetBoolean().ShouldBeTrue();
        (await StepAsync(owner, gym)).ShouldBe("Todo");

        var first = await (await owner.PostAsync(new Uri($"/api/v1/gyms/{gym}/payments/connect", UriKind.Relative), null, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        first.GetProperty("url").GetString().ShouldStartWith("https://connect.stripe.test/");
        await owner.PostAsync(new Uri($"/api/v1/gyms/{gym}/payments/connect", UriKind.Relative), null, Ct);
        _stripe.AccountsCreated.ShouldBe([gym], "one account per gym; the second call only makes a new link");
        _stripe.Links.Count.ShouldBe(2);
        _stripe.Links[0].ReturnUrl.ToString().ShouldBe("http://localhost:5173/dashboard/settings/payments?stripe=return");
        (await owner.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/payments/account", Ct)).GetProperty("status").GetString().ShouldBe("DetailsNeeded");

        // Stripe finishes checking the gym: account.updated arrives (twice, as webhooks may), signed with the second secret.
        var payload = AccountUpdated($"acct_{gym:N}", gym, charges: true);
        (await PostWebhookAsync(payload, WebhookSecret)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await PostWebhookAsync(payload, WebhookSecret)).StatusCode.ShouldBe(HttpStatusCode.OK);
        await _api.Services.GetRequiredService<InboxProcessor>().ProcessBatchAsync(Ct);

        var after = await owner.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/payments/account", Ct);
        after.GetProperty("status").GetString().ShouldBe("Ready");
        after.GetProperty("onboardingCompletedAt").ValueKind.ShouldBe(JsonValueKind.String);
        (await StepAsync(owner, gym)).ShouldBe("Done");
        var stored = await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM billing.inbox_messages WHERE external_key = $1", $"evt_{gym:N}");
        stored.ShouldBe(1, "a repeated event ID is stored once");
    }

    [Fact]
    public async Task Returning_from_onboarding_asks_Stripe_right_away()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var owner = Client((await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"])).UserId);
        await owner.PostAsync(new Uri($"/api/v1/gyms/{gym}/payments/connect", UriKind.Relative), null, Ct);
        _stripe.State = new ConnectedAccountState(ChargesEnabled: true, PayoutsEnabled: false, DetailsSubmitted: true);

        var refreshed = await owner.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/payments/account?refresh=true", Ct);
        refreshed.GetProperty("status").GetString().ShouldBe("Ready");
        refreshed.GetProperty("payoutsEnabled").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task Unsigned_or_forged_webhooks_are_refused_and_stored_nowhere()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var payload = AccountUpdated("acct_forged", gym, charges: true);
        (await PostWebhookAsync(payload, "whsec_attacker")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/stripe") { Content = new StringContent(payload, Encoding.UTF8, "application/json") };
        (await _api.CreateClient().SendAsync(request, Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM billing.inbox_messages WHERE external_key = $1", $"evt_{gym:N}")).ShouldBe(0);
    }

    [Fact]
    public async Task Only_the_owner_connects_and_cash_only_gyms_finish_the_checklist_without_Stripe()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var manager = Client((await TestData.AddPersonAsync(Admin, gym, roles: ["Manager"])).UserId);
        var owner = Client((await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"])).UserId);
        (await manager.PostAsync(new Uri($"/api/v1/gyms/{gym}/payments/connect", UriKind.Relative), null, Ct)).ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");

        (await owner.PostAsync(new Uri($"/api/v1/gyms/{gym}/onboarding/payments/manual-only", UriKind.Relative), null, Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await StepAsync(owner, gym)).ShouldBe("Done");
    }

    [Fact]
    public async Task Without_Stripe_keys_the_server_says_card_payments_arent_set_up()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var userId = (await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"])).UserId;
        var plain = fixture.Api.CreateClient();
        plain.DefaultRequestHeaders.Add(TestLogin.Header, userId.ToString());

        (await plain.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/payments/account", Ct)).GetProperty("stripeConfigured").GetBoolean().ShouldBeFalse();
        (await plain.PostAsync(new Uri($"/api/v1/gyms/{gym}/payments/connect", UriKind.Relative), null, Ct)).ShouldBeProblem(HttpStatusCode.Conflict, "billing.stripe_not_configured");
    }

    private async Task<string?> StepAsync(HttpClient owner, Guid gym)
    {
        var onboarding = await owner.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/onboarding", Ct);
        return onboarding.GetProperty("steps").EnumerateArray().Single(s => s.GetProperty("key").GetString() == "payments").GetProperty("status").GetString();
    }

    private static string AccountUpdated(string accountRef, Guid gym, bool charges) => JsonSerializer.Serialize(new
    {
        id = $"evt_{gym:N}",
        @object = "event",
        type = "account.updated",
        created = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        livemode = false,
        data = new
        {
            @object = new
            {
                id = accountRef,
                @object = "account",
                charges_enabled = charges,
                payouts_enabled = charges,
                details_submitted = true,
                metadata = new Dictionary<string, string> { ["gym_id"] = gym.ToString() },
            },
        },
    });

    private Task<HttpResponseMessage> PostWebhookAsync(string payload, string secret)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/stripe") { Content = new StringContent(payload, Encoding.UTF8, "application/json") };
        request.Headers.Add("Stripe-Signature", EventUtility.GenerateSignatureHeader(payload, secret));
        return _api.CreateClient().SendAsync(request, Ct);
    }

    private HttpClient Client(Guid userId)
    {
        var client = _api.CreateClient();
        client.DefaultRequestHeaders.Add(TestLogin.Header, userId.ToString());
        return client;
    }

    /// <summary>Stands in for Stripe: account IDs derived from the gym, so a test can send a matching webhook.</summary>
    private sealed class FakeStripe : IStripeGateway
    {
        public List<Guid> AccountsCreated { get; } = [];

        public List<(string Account, Uri RefreshUrl, Uri ReturnUrl)> Links { get; } = [];

        public ConnectedAccountState State { get; set; } = new(false, false, false);

        public Task<string> CreateConnectedAccountAsync(Guid gymId, string gymName, string? email, CancellationToken cancellationToken)
        {
            AccountsCreated.Add(gymId);
            return Task.FromResult($"acct_{gymId:N}");
        }

        public Task<Uri> CreateOnboardingLinkAsync(string accountRef, Uri refreshUrl, Uri returnUrl, CancellationToken cancellationToken)
        {
            Links.Add((accountRef, refreshUrl, returnUrl));
            return Task.FromResult(new Uri($"https://connect.stripe.test/setup/{accountRef}/{Links.Count}"));
        }

        public Task<ConnectedAccountState> GetAccountStateAsync(string accountRef, CancellationToken cancellationToken) => Task.FromResult(State);
    }
}
