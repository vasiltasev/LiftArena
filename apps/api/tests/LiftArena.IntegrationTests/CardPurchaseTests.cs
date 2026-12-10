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

/// <summary>#35: buying by card. The plan waits as Incomplete; only Stripe's (signed) webhook activates it and records the payment.</summary>
[Collection(OutboxCollection.Name)]
public sealed class CardPurchaseTests(DatabaseFixture fixture) : IAsyncLifetime
{
    private const string WebhookSecret = "whsec_card_purchase_tests";
    private readonly FakeStripe _stripe = new();
    private readonly CheckInWorld _world = new(fixture);
    private WebApplicationFactory<Program> _api = null!;

    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _api = fixture.Api.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Stripe:SecretKey", "sk_test_fake");
            builder.UseSetting("Stripe:PublishableKey", "pk_test_fake");
            builder.UseSetting("Stripe:WebhookSecrets:0", WebhookSecret);
            builder.ConfigureTestServices(services => services.AddSingleton<IStripeGateway>(_stripe));
        });
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => _api.DisposeAsync();

    [Fact]
    public async Task A_monthly_offer_waits_for_Stripe_then_activates_and_renews_from_invoices()
    {
        var gym = await GymTakingCardsAsync();
        var member = Client(gym.MemberUserId);
        var key = Guid.NewGuid().ToString();

        var first = await PurchaseAsync(member, gym, gym.Monthly, key);
        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        var checkout = await first.Content.ReadFromJsonAsync<JsonElement>(Ct);
        checkout.GetProperty("mode").GetString().ShouldBe("Subscription");
        checkout.GetProperty("stripeAccountRef").GetString().ShouldBe(Account(gym));
        checkout.GetProperty("publishableKey").GetString().ShouldBe("pk_test_fake");
        checkout.GetProperty("total").GetProperty("amount").GetInt64().ShouldBe(100_00);
        var memberPlanId = checkout.GetProperty("memberPlanId").GetGuid();

        // A retried request (lost answer) returns the same checkout: one subscription, one customer, one price.
        (await (await PurchaseAsync(member, gym, gym.Monthly, key)).Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("clientSecret").GetString()
            .ShouldBe(checkout.GetProperty("clientSecret").GetString());
        _stripe.Subscriptions.Count.ShouldBe(1);
        _stripe.CustomersCreated.ShouldBe(1);
        _stripe.Prices.ShouldBe([($"prod_{gym.Monthly:N}", 100_00, "month")]);

        // Not usable and not listed until Stripe says it's paid.
        (await PlansAsync(member, gym)).GetArrayLength().ShouldBe(0);

        var subscription = _stripe.Subscriptions.Single();
        var start = DateTimeOffset.UtcNow.AddMinutes(-1);
        await PaidAsync("in_first", subscription.Key, 100_00, start, start.AddMonths(1), subscription.Value.Metadata);
        await PaidAsync("in_first", subscription.Key, 100_00, start, start.AddMonths(1), subscription.Value.Metadata, eventId: "evt_retry"); // a second event for the same invoice

        var plans = await PlansAsync(member, gym);
        plans.GetArrayLength().ShouldBe(1);
        plans[0].GetProperty("id").GetGuid().ShouldBe(memberPlanId);
        plans[0].GetProperty("status").GetString().ShouldBe("Active");
        plans[0].GetProperty("provider").GetString().ShouldBe("Stripe");
        var payments = (await member.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym.Gym}/me/payments", Ct)).GetProperty("items");
        payments.GetArrayLength().ShouldBe(1, "one invoice, recorded once");
        payments[0].GetProperty("method").GetString().ShouldBe("Card");

        // The member can come in now (CanUse sees an Active plan).
        var status = await _world.Client(gym.DeskUserId).GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym.Gym}/members/{gym.MemberGymUserId}/checkin-status?locationId={gym.Location}", Ct);
        status.GetProperty("canEnter").GetBoolean().ShouldBeTrue();

        // Next month's invoice renews it, with Stripe's dates.
        var renewal = start.AddMonths(1);
        await PaidAsync("in_second", subscription.Key, 100_00, renewal, renewal.AddMonths(1), subscription.Value.Metadata);
        var renewed = (await PlansAsync(member, gym))[0];
        renewed.GetProperty("currentPeriodEnd").GetDateTimeOffset().ShouldBe(renewal.AddMonths(1), TimeSpan.FromSeconds(1));
        (await member.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym.Gym}/me/payments", Ct)).GetProperty("items").GetArrayLength().ShouldBe(2);
    }

    [Fact]
    public async Task The_first_payment_carries_the_joining_fee_as_its_own_row()
    {
        var gym = await GymTakingCardsAsync();
        await TestData.ExecuteAsync(Admin, "UPDATE billing.plans SET joining_fee_amount = 50000 WHERE id = $1", gym.Monthly);
        var member = Client(gym.MemberUserId);

        var checkout = await (await PurchaseAsync(member, gym, gym.Monthly)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        checkout.GetProperty("total").GetProperty("amount").GetInt64().ShouldBe(100_00 + 500_00);
        var subscription = _stripe.Subscriptions.Single();
        subscription.Value.JoiningFee.ShouldBe(500_00);

        await PaidAsync("in_fee", subscription.Key, 600_00, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMonths(1), subscription.Value.Metadata);
        var payments = (await member.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym.Gym}/me/payments", Ct)).GetProperty("items").EnumerateArray()
            .Select(p => (p.GetProperty("kind").GetString(), p.GetProperty("amount").GetProperty("amount").GetInt64())).OrderBy(p => p.Item1).ToList();
        payments.ShouldBe([("JoiningFee", 500_00L), ("Plan", 100_00L)]);
    }

    [Fact]
    public async Task A_day_pass_is_one_payment_that_activates_on_payment_intent_succeeded()
    {
        var gym = await GymTakingCardsAsync();
        var member = Client(gym.MemberUserId);
        var checkout = await (await PurchaseAsync(member, gym, gym.DayPass)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        checkout.GetProperty("mode").GetString().ShouldBe("Payment");
        var intent = _stripe.Intents.Single();
        intent.Value.Amount.ShouldBe(100_00);

        _stripe.PaidIntents[intent.Key] = new PaidIntent(intent.Key, true, 100_00, "MKD", intent.Value.Metadata);
        await WebhookAsync("payment_intent.succeeded", intent.Key, "payment_intent", $"evt_{intent.Key}");

        var plans = await PlansAsync(member, gym);
        plans[0].GetProperty("status").GetString().ShouldBe("Active");
        plans[0].GetProperty("billingType").GetString().ShouldBe("OneTime");
    }

    [Fact]
    public async Task Buying_is_refused_without_card_payments_or_with_the_offer_already_running()
    {
        var notReady = await _world.DeskAsync(Ct);
        (await PurchaseAsync(Client(notReady.MemberUserId), notReady, notReady.Monthly)).ShouldBeProblem(HttpStatusCode.Conflict, "billing.card_payments_unavailable");

        var gym = await GymTakingCardsAsync();
        await _world.SellAsync(gym, gym.Monthly, Ct); // bought at the desk already
        (await PurchaseAsync(Client(gym.MemberUserId), gym, gym.Monthly)).ShouldBeProblem(HttpStatusCode.Conflict, "billing.already_have_plan");
        (await PurchaseAsync(Client(gym.MemberUserId), gym, Guid.CreateVersion7())).ShouldBeProblem(HttpStatusCode.NotFound, "billing.plan_not_found");
    }

    [Fact]
    public async Task An_invoice_for_another_subscription_or_gym_activates_nothing()
    {
        var gym = await GymTakingCardsAsync();
        var member = Client(gym.MemberUserId);
        await PurchaseAsync(member, gym, gym.Monthly);
        var subscription = _stripe.Subscriptions.Single();

        // Right metadata, wrong subscription (someone else's invoice pointing at this plan): ignored.
        await PaidAsync("in_wrong_sub", "sub_someone_else", 100_00, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMonths(1), subscription.Value.Metadata);
        // Another gym's ID: the plan isn't visible there (row-level security), so nothing happens.
        var other = new Dictionary<string, string>(subscription.Value.Metadata) { ["gym_id"] = Guid.CreateVersion7().ToString() };
        await PaidAsync("in_wrong_gym", subscription.Key, 100_00, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMonths(1), other);

        (await PlansAsync(member, gym)).GetArrayLength().ShouldBe(0);
        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM billing.payments WHERE gym_id = $1", gym.Gym)).ShouldBe(0);
    }

    [Fact]
    public async Task A_promo_code_discounts_the_price_not_the_joining_fee_and_counts_once_paid()
    {
        var gym = await GymTakingCardsAsync();
        await TestData.ExecuteAsync(Admin, "UPDATE billing.plans SET joining_fee_amount = 50000 WHERE id = $1", gym.Monthly);
        var owner = Client((await TestData.AddPersonAsync(Admin, gym.Gym, roles: ["Owner"])).UserId);
        var created = await owner.PostAsJsonAsync($"/api/v1/gyms/{gym.Gym}/promo-codes",
            new { code = "spring-20", percentOff = 20, duration = "Repeating", durationMonths = 3, maxRedemptions = 1, planIds = new[] { gym.Monthly } }, Ct);
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        var promoId = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        (await owner.PostAsJsonAsync($"/api/v1/gyms/{gym.Gym}/promo-codes", new { code = "SPRING-20", percentOff = 10, duration = "Once", planIds = new[] { gym.Monthly } }, Ct))
            .ShouldBeProblem(HttpStatusCode.Conflict, "billing.promo_code_taken");

        var member = Client(gym.MemberUserId);
        var quote = await member.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym.Gym}/plans/{gym.Monthly}/quote?promoCode=Spring-20", Ct);
        quote.GetProperty("discountedPrice").GetProperty("amount").GetInt64().ShouldBe(80_00);
        quote.GetProperty("firstPayment").GetProperty("amount").GetInt64().ShouldBe(80_00 + 500_00, "the joining fee isn't discounted");
        quote.GetProperty("promoDurationMonths").GetInt32().ShouldBe(3);

        var checkout = await (await PurchaseAsync(member, gym, gym.Monthly, promo: "spring-20")).Content.ReadFromJsonAsync<JsonElement>(Ct);
        checkout.GetProperty("total").GetProperty("amount").GetInt64().ShouldBe(580_00);
        var subscription = _stripe.Subscriptions.Single();
        subscription.Value.Coupon.ShouldNotBeNull("the coupon sits on the offer's item");
        _stripe.Coupons.ShouldHaveSingleItem().ShouldBe((promoId, 20, null, "repeating", 3));

        // Abandoned checkouts don't use up the code; a paid one does.
        (await owner.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym.Gym}/promo-codes", Ct))[0].GetProperty("timesUsed").GetInt32().ShouldBe(0);
        await PaidAsync("in_promo", subscription.Key, 580_00, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMonths(1), subscription.Value.Metadata);
        (await owner.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym.Gym}/promo-codes", Ct))[0].GetProperty("timesUsed").GetInt32().ShouldBe(1);

        // The limit was 1: the next member is told it's used up.
        var second = await _world.AccountAsync(Ct);
        await TestData.AddUserToGymAsync(Admin, gym.Gym, second, "Active", null, "Member");
        (await PurchaseAsync(Client(second), gym, gym.Monthly, promo: "SPRING-20")).ShouldBeProblem(HttpStatusCode.Conflict, "billing.promo_used_up");
    }

    [Fact]
    public async Task An_amount_off_comes_off_a_one_time_payment_and_wrong_codes_are_refused()
    {
        var gym = await GymTakingCardsAsync();
        var owner = Client((await TestData.AddPersonAsync(Admin, gym.Gym, roles: ["Owner"])).UserId);
        await owner.PostAsJsonAsync($"/api/v1/gyms/{gym.Gym}/promo-codes",
            new { code = "PASS30", amountOff = new { amount = 30_00, currency = "MKD" }, duration = "Once", planIds = new[] { gym.DayPass } }, Ct);
        var member = Client(gym.MemberUserId);

        (await member.GetAsync(new Uri($"/api/v1/gyms/{gym.Gym}/plans/{gym.Monthly}/quote?promoCode=PASS30", UriKind.Relative), Ct))
            .ShouldBeProblem(HttpStatusCode.BadRequest, "billing.promo_invalid"); // not for this offer
        (await PurchaseAsync(member, gym, gym.DayPass, promo: "NOPE-123")).ShouldBeProblem(HttpStatusCode.BadRequest, "billing.promo_invalid");

        await PurchaseAsync(member, gym, gym.DayPass, promo: "pass30");
        _stripe.Intents.Single().Value.Amount.ShouldBe(100_00 - 30_00);
        (await owner.PostAsJsonAsync($"/api/v1/gyms/{gym.Gym}/promo-codes", new { code = "X", percentOff = 120, duration = "Once", planIds = Array.Empty<Guid>() }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    private async Task<CheckInWorld.Desk> GymTakingCardsAsync()
    {
        var gym = await _world.DeskAsync(Ct);
        await TestData.ExecuteAsync(Admin,
            "INSERT INTO billing.gym_payment_accounts (gym_id, stripe_account_ref, charges_enabled, payouts_enabled, details_submitted, created_at, updated_at) VALUES ($1, $2, true, true, true, now(), now())",
            gym.Gym, Account(gym));
        return gym;
    }

    private static string Account(CheckInWorld.Desk gym) => $"acct_{gym.Gym:N}";

    private Task<HttpResponseMessage> PurchaseAsync(HttpClient client, CheckInWorld.Desk gym, Guid planId, string? key = null, string? promo = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/gyms/{gym.Gym}/plans/{planId}/purchase");
        if (promo is not null)
        {
            request.Content = JsonContent.Create(new { promoCode = promo });
        }

        request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        return client.SendAsync(request, Ct);
    }

    private async Task<JsonElement> PlansAsync(HttpClient client, CheckInWorld.Desk gym) =>
        await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym.Gym}/me/plans", Ct);

    /// <summary>Stripe reports an invoice paid: the fake answers the read-back, a signed invoice.paid arrives, the inbox runs.</summary>
    private Task PaidAsync(
        string invoiceRef, string subscriptionRef, long amount, DateTimeOffset start, DateTimeOffset end, IReadOnlyDictionary<string, string> metadata, string? eventId = null)
    {
        _stripe.Invoices[invoiceRef] = new PaidInvoice(invoiceRef, subscriptionRef, true, amount, "MKD", start, end, metadata);
        return WebhookAsync("invoice.paid", invoiceRef, "invoice", eventId ?? $"evt_{invoiceRef}");
    }

    private async Task WebhookAsync(string type, string objectRef, string objectType, string eventId)
    {
        var accountRef = _stripe.Subscriptions.Values.Select(s => s.Account).Concat(_stripe.Intents.Values.Select(i => i.Account)).First();
        var payload = JsonSerializer.Serialize(new
        {
            id = eventId,
            @object = "event",
            type,
            account = accountRef,
            created = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            livemode = false,
            data = new { @object = new { id = objectRef, @object = objectType } },
        });
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/stripe") { Content = new StringContent(payload, Encoding.UTF8, "application/json") };
        request.Headers.Add("Stripe-Signature", EventUtility.GenerateSignatureHeader(payload, WebhookSecret));
        (await _api.CreateClient().SendAsync(request, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        await _api.Services.GetRequiredService<InboxProcessor>().ProcessBatchAsync(Ct);
    }

    private HttpClient Client(Guid userId)
    {
        var client = _api.CreateClient();
        client.DefaultRequestHeaders.Add(TestLogin.Header, userId.ToString());
        return client;
    }
}
