using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using LiftArena.Billing.Payments.Stripe;
using LiftArena.Notifications.Email.Sending;
using LiftArena.SharedKernel.Messaging;
using LiftArena.Tenancy.Contracts;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Stripe;

namespace LiftArena.IntegrationTests;

/// <summary>#38: gyms paying LiftArena: plans, Stripe Checkout and webhooks, plan limits, bank transfers, trial reminders.</summary>
[Collection(OutboxCollection.Name)]
public sealed class PlatformBillingTests(DatabaseFixture fixture) : IAsyncLifetime
{
    private const string WebhookSecret = "whsec_platform_billing_tests";
    private static readonly TimeZoneInfo Skopje = TimeZoneInfo.FindSystemTimeZoneById("Europe/Skopje");
    private readonly FakeStripe _stripe = new();
    private readonly CapturingSender _emails = new();
    private readonly CheckInWorld _world = new(fixture);
    private WebApplicationFactory<Program> _api = null!;

    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _api = fixture.Api.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Stripe:SecretKey", "sk_test_fake");
            builder.UseSetting("Stripe:WebhookSecrets:0", WebhookSecret);
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<IStripeGateway>(_stripe);
                services.AddSingleton<IPlatformStripeGateway>(_stripe);
                services.AddSingleton(_emails);
                services.AddTransient<IEmailSender>(sp => sp.GetRequiredService<CapturingSender>());
            });
        });
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => _api.DisposeAsync();

    [Fact]
    public async Task The_three_plans_are_seeded_with_yearly_prices_of_ten_months()
    {
        var plans = (await _api.CreateClient().GetFromJsonAsync<JsonElement>("/api/v1/public/platform-plans", Ct)).EnumerateArray()
            .ToDictionary(p => p.GetProperty("code").GetString()!);

        plans["starter"].GetProperty("monthlyPrice").GetProperty("amount").GetInt64().ShouldBe(1990_00);
        plans["starter"].GetProperty("yearlyPrice").GetProperty("amount").GetInt64().ShouldBe(19900_00);
        (plans["starter"].GetProperty("maxLocations").GetInt32(), plans["starter"].GetProperty("maxActiveMembers").GetInt32()).ShouldBe((1, 200));
        plans["pro"].GetProperty("monthlyPrice").GetProperty("amount").GetInt64().ShouldBe(3990_00);
        plans["business"].GetProperty("monthlyPrice").GetProperty("amount").GetInt64().ShouldBe(7990_00);
        plans["business"].GetProperty("maxLocations").ValueKind.ShouldBe(JsonValueKind.Null, "unlimited");
    }

    [Fact]
    public async Task An_owner_pays_in_Stripe_Checkout_and_the_gym_follows_what_Stripe_says()
    {
        var gym = await TrialGymAsync(TimeSpan.FromDays(9));
        var owner = Client((await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"])).UserId);
        var manager = Client((await TestData.AddPersonAsync(Admin, gym, roles: ["Manager"])).UserId);

        var trial = await owner.GetFromJsonAsync<JsonElement>(Url(gym, "subscription"), Ct);
        trial.GetProperty("gymStatus").GetString().ShouldBe("Trial");
        trial.GetProperty("limits").GetProperty("planCode").GetString().ShouldBe("business", "a trial can try everything");
        (await manager.PostAsJsonAsync(Url(gym, "subscription/checkout"), new { planCode = "pro", interval = "Year" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var checkout = await owner.PostAsJsonAsync(Url(gym, "subscription/checkout"), new { planCode = "pro", interval = "Year" }, Ct);
        checkout.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await checkout.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("url").GetString().ShouldStartWith("https://checkout.stripe.test/");
        _stripe.Checkouts.ShouldHaveSingleItem().ShouldBe(($"cus_platform_{gym:N}", "price_platform_prod_platform_pro_year", gym));
        (await owner.GetFromJsonAsync<JsonElement>(Url(gym, "subscription"), Ct)).GetProperty("gymStatus").GetString().ShouldBe("Trial", "nothing is paid until Stripe says so");

        // Stripe: Checkout completed, the subscription is active.
        var subscription = $"sub_platform_{gym:N}";
        SetPlatformSubscription(gym, subscription, "active");
        _stripe.CheckoutSubscriptions[$"cs_{gym:N}"] = subscription;
        await WebhookAsync("checkout.session.completed", new { id = $"cs_{gym:N}", @object = "checkout.session" }, $"evt_cs_{gym:N}");

        var paid = await owner.GetFromJsonAsync<JsonElement>(Url(gym, "subscription"), Ct);
        (paid.GetProperty("gymStatus").GetString(), paid.GetProperty("planCode").GetString(), paid.GetProperty("interval").GetString()).ShouldBe(("Active", "pro", "Year"));
        paid.GetProperty("limits").GetProperty("maxLocations").GetInt32().ShouldBe(3);
        paid.GetProperty("canOpenPortal").GetBoolean().ShouldBeTrue();
        (await owner.PostAsJsonAsync(Url(gym, "subscription/checkout"), new { planCode = "business", interval = "Month" }, Ct))
            .ShouldBeProblem(HttpStatusCode.Conflict, "billing.platform_already_subscribed");
        (await owner.PostAsync(Url(gym, "subscription/portal"), null, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        // A renewal fails: past due, the gym still works.
        SetPlatformSubscription(gym, subscription, "past_due");
        await WebhookAsync("invoice.payment_failed",
            new { id = $"in_failed_{gym:N}", @object = "invoice", parent = new { type = "subscription_details", subscription_details = new { subscription } } }, $"evt_failed_{gym:N}");
        (await owner.GetFromJsonAsync<JsonElement>(Url(gym, "subscription"), Ct)).GetProperty("gymStatus").GetString().ShouldBe("PastDue");
        (await CreateLocationAsync(owner, gym, "Centar")).StatusCode.ShouldBe(HttpStatusCode.Created);

        // Every retry failed: Stripe ends the subscription and the gym becomes read-only, but can still choose a plan.
        SetPlatformSubscription(gym, subscription, "canceled");
        await WebhookAsync("customer.subscription.deleted", new { id = subscription, @object = "subscription" }, $"evt_deleted_{gym:N}");
        (await owner.GetFromJsonAsync<JsonElement>(Url(gym, "subscription"), Ct)).GetProperty("gymStatus").GetString().ShouldBe("Cancelled");
        (await CreateLocationAsync(owner, gym, "Aerodrom")).ShouldBeProblem(HttpStatusCode.Forbidden, "tenancy.gym_read_only");
        (await owner.PostAsJsonAsync(Url(gym, "subscription/checkout"), new { planCode = "starter", interval = "Month" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_bank_transfer_puts_the_gym_on_a_plan_whose_limits_stop_new_locations_and_members()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var tiny = await TinyPlanAsync();
        var owner = Client((await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"])).UserId);
        var paidUntil = Today().AddDays(30);

        (await Client(Guid.CreateVersion7()).PostAsJsonAsync($"/api/v1/admin/gyms/{gym}/manual-payment", new { planCode = tiny, interval = "Month", paidUntil = Iso(paidUntil) }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden, "platform admins only");
        (await AdminClient().PostAsJsonAsync($"/api/v1/admin/gyms/{gym}/manual-payment", new { planCode = tiny, interval = "Month", paidUntil = Iso(Today().AddDays(-1)) }, Ct))
            .ShouldBeProblem(HttpStatusCode.BadRequest, "billing.platform_paid_until_invalid");
        var recorded = await AdminClient().PostAsJsonAsync($"/api/v1/admin/gyms/{gym}/manual-payment", new { planCode = tiny, interval = "Month", paidUntil = Iso(paidUntil) }, Ct);
        recorded.StatusCode.ShouldBe(HttpStatusCode.OK);
        var row = await recorded.Content.ReadFromJsonAsync<JsonElement>(Ct);
        (row.GetProperty("planCode").GetString(), row.GetProperty("provider").GetString(), row.GetProperty("status").GetString()).ShouldBe((tiny, "Manual", "Active"));
        (await AdminClient().GetFromJsonAsync<JsonElement>("/api/v1/admin/gyms", Ct)).EnumerateArray().Any(g => g.GetProperty("gymId").GetGuid() == gym).ShouldBeTrue();

        // One location, one member on this plan.
        (await CreateLocationAsync(owner, gym, "Centar")).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await CreateLocationAsync(owner, gym, "Aerodrom")).ShouldBeProblem(HttpStatusCode.Conflict, "tenancy.plan_limit_locations");
        var first = await _world.AccountAsync(Ct);
        (await Client(first).PostAsync($"/api/v1/gyms/{gym}/join", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await Client(await _world.AccountAsync(Ct)).PostAsync($"/api/v1/gyms/{gym}/join", null, Ct)).ShouldBeProblem(HttpStatusCode.Conflict, "tenancy.plan_limit_members");
        (await Client(first).PostAsync($"/api/v1/gyms/{gym}/join", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK, "joining again isn't a new member");

        var usage = (await owner.GetFromJsonAsync<JsonElement>(Url(gym, "subscription"), Ct)).GetProperty("usage");
        (usage.GetProperty("activeLocations").GetInt32(), usage.GetProperty("activeMembers").GetInt32()).ShouldBe((1, 1));
    }

    [Fact]
    public async Task A_bank_transfer_that_ran_out_makes_the_gym_read_only()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        await TestData.ExecuteAsync(Admin, "UPDATE tenancy.gyms SET paid_until = now() - interval '1 hour' WHERE id = $1", gym);
        var owner = Client((await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"])).UserId);

        (await CreateLocationAsync(owner, gym, "Centar")).ShouldBeProblem(HttpStatusCode.Forbidden, "tenancy.gym_read_only");
    }

    [Fact]
    public async Task Owners_are_reminded_on_days_10_and_13_once_and_trials_that_ran_out_are_suspended()
    {
        var gym = await TrialGymAsync(TimeSpan.FromDays(3.5)); // day 10.5 of 14: four days left (rounded up)
        var ownerUser = await _world.AccountAsync(Ct);
        await TestData.AddUserToGymAsync(Admin, gym, ownerUser, "Active", null, "Owner");
        var email = await TestData.ScalarAsync<string>(Admin, "SELECT email FROM identity.users WHERE id = $1", ownerUser);
        var ended = await TrialGymAsync(TimeSpan.FromDays(-1));

        await TrialChecksAsync();
        await TrialChecksAsync(); // the next day's run (same days left) sends nothing new

        var sent = _emails.Sent.Where(e => e.To == email).ToList();
        sent.ShouldHaveSingleItem().Subject.ShouldContain("4 days");
        (await TestData.ScalarAsync<string>(Admin, "SELECT status FROM tenancy.gyms WHERE id = $1", ended)).ShouldBe("Suspended");
        (await TestData.ScalarAsync<string>(Admin, "SELECT status FROM tenancy.gyms WHERE id = $1", gym)).ShouldBe("Trial");
    }

    private async Task TrialChecksAsync()
    {
        await using (var scope = _api.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ITenancyApi>().RunDailyTrialChecksAsync(Ct);
        }

        var outbox = _api.Services.GetRequiredService<OutboxProcessor>();
        while (await outbox.ProcessBatchAsync(Ct) > 0)
        {
        }
    }

    private async Task<Guid> TrialGymAsync(TimeSpan left)
    {
        var gym = await TestData.CreateGymAsync(Admin);
        await TestData.ExecuteAsync(Admin, "UPDATE tenancy.gyms SET status = 'Trial', trial_ends_at = now() + $2 WHERE id = $1", gym, left);
        return gym;
    }

    /// <summary>A plan of its own (1 location, 1 member) so the limits can be reached without touching the shared seeded plans.</summary>
    private async Task<string> TinyPlanAsync()
    {
        var code = $"tiny-{Guid.NewGuid():N}"[..20];
        await TestData.ExecuteAsync(Admin, """
            INSERT INTO billing.platform_plans (id, code, name, monthly_price_amount, monthly_price_currency, yearly_price_amount, yearly_price_currency,
                max_locations, max_active_members, sms_monthly_quota, analytics_level, sort_order, is_active, created_at, updated_at)
            VALUES ($1, $2, 'Tiny', 100, 'MKD', 1000, 'MKD', 1, 1, 0, 'Basic', 99, true, now(), now())
            """, Guid.CreateVersion7(), code);
        return code;
    }

    private void SetPlatformSubscription(Guid gym, string subscription, string status) =>
        _stripe.PlatformSubscriptions[subscription] = new PlatformSubscriptionState(
            subscription, $"cus_platform_{gym:N}", status, "price_platform_prod_platform_pro_year", DateTimeOffset.UtcNow.AddYears(1), false,
            new Dictionary<string, string> { ["gym_id"] = gym.ToString() });

    /// <summary>A signed event on LiftArena's own account (no "account" field), then one inbox run.</summary>
    private async Task WebhookAsync(string type, object dataObject, string eventId)
    {
        var payload = JsonSerializer.Serialize(new
        {
            id = eventId,
            @object = "event",
            type,
            created = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            livemode = false,
            data = new { @object = dataObject },
        });
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/stripe") { Content = new StringContent(payload, Encoding.UTF8, "application/json") };
        request.Headers.Add("Stripe-Signature", EventUtility.GenerateSignatureHeader(payload, WebhookSecret));
        (await _api.CreateClient().SendAsync(request, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        await _api.Services.GetRequiredService<InboxProcessor>().ProcessBatchAsync(Ct);
    }

    private Task<HttpResponseMessage> CreateLocationAsync(HttpClient owner, Guid gym, string name) =>
        owner.PostAsJsonAsync(Url(gym, "locations"), new { name, timeZone = "Europe/Skopje" }, Ct);

    private static DateOnly Today() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Skopje).DateTime);

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Url(Guid gym, string path) => $"/api/v1/gyms/{gym}/{path}";

    private HttpClient AdminClient()
    {
        var client = Client(Guid.CreateVersion7());
        client.DefaultRequestHeaders.Add(TestLogin.PlatformAdminHeader, "true");
        return client;
    }

    private HttpClient Client(Guid userId)
    {
        var client = _api.CreateClient();
        client.DefaultRequestHeaders.Add(TestLogin.Header, userId.ToString());
        return client;
    }
}
