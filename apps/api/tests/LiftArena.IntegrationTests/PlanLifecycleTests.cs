using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using LiftArena.Billing.Payments.Stripe;
using LiftArena.SharedKernel.Auditing;
using LiftArena.SharedKernel.Messaging;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Stripe;

namespace LiftArena.IntegrationTests;

/// <summary>#36: cancelling, the commitment override, freezes, failed payments, a new card and refunds.</summary>
[Collection(OutboxCollection.Name)]
public sealed class PlanLifecycleTests(DatabaseFixture fixture) : IAsyncLifetime
{
    private const string WebhookSecret = "whsec_plan_lifecycle_tests";
    private static readonly TimeZoneInfo Skopje = TimeZoneInfo.FindSystemTimeZoneById("Europe/Skopje");
    private readonly FakeStripe _stripe = new();
    private readonly CheckInWorld _world = new(fixture);
    private WebApplicationFactory<Program> _api = null!;

    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Skopje).DateTime);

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
    public async Task A_card_plan_ends_at_the_end_of_the_period_can_be_kept_and_is_closed_by_Stripe()
    {
        var (gym, planId, subscription) = await CardPlanAsync();
        var member = Client(gym.MemberUserId);

        var cancelled = await PlanAsync(await member.PostAsJsonAsync(Url(gym, $"member-plans/{planId}/cancel"), new { reason = "Moving away" }, Ct));
        cancelled.GetProperty("cancelAtPeriodEnd").GetBoolean().ShouldBeTrue();
        cancelled.GetProperty("cancellationReason").GetString().ShouldBe("Moving away");
        cancelled.GetProperty("status").GetString().ShouldBe("Active", "it runs until the end of the paid period");
        await member.PostAsJsonAsync(Url(gym, $"member-plans/{planId}/cancel"), new { }, Ct); // asking twice changes nothing
        _stripe.CancelChanges.ShouldBe([(subscription, true)]);

        var kept = await PlanAsync(await member.PostAsync(Url(gym, $"member-plans/{planId}/undo-cancel"), null, Ct));
        kept.GetProperty("cancelAtPeriodEnd").GetBoolean().ShouldBeFalse();
        _stripe.CancelChanges.Last().ShouldBe((subscription, false));
        (await member.PostAsync(Url(gym, $"member-plans/{planId}/undo-cancel"), null, Ct)).ShouldBeProblem(HttpStatusCode.Conflict, "billing.not_cancelling");

        // Cancelled again, then the period ends: Stripe deletes the subscription.
        await member.PostAsJsonAsync(Url(gym, $"member-plans/{planId}/cancel"), new { }, Ct);
        _stripe.SubscriptionStates[subscription] = new SubscriptionState(subscription, "canceled", _stripe.Subscriptions[subscription].Metadata);
        await WebhookAsync(gym, "customer.subscription.deleted", subscription, "subscription", $"evt_deleted_{subscription}");

        (await MyPlansAsync(member, gym))[0].GetProperty("status").GetString().ShouldBe("Cancelled");
    }

    [Fact]
    public async Task The_minimum_commitment_blocks_cancelling_until_an_owner_or_manager_overrides_it()
    {
        var gym = await _world.DeskAsync(Ct);
        await TestData.ExecuteAsync(Admin, "UPDATE billing.plans SET minimum_commitment_months = 3 WHERE id = $1", gym.Monthly);
        await _world.SellAsync(gym, gym.Monthly, Ct);
        var member = Client(gym.MemberUserId);
        var planId = (await MyPlansAsync(member, gym))[0].GetProperty("id").GetGuid();

        (await member.PostAsJsonAsync(Url(gym, $"member-plans/{planId}/cancel"), new { }, Ct)).ShouldBeProblem(HttpStatusCode.Conflict, "billing.commitment_not_over");
        (await Client(gym.DeskUserId).PostAsJsonAsync(Url(gym, $"member-plans/{planId}/override-commitment"), new { reason = "Injury" }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden, "front desk can't override");

        var manager = Client((await TestData.AddPersonAsync(Admin, gym.Gym, roles: ["Manager"])).UserId);
        (await manager.PostAsJsonAsync(Url(gym, $"member-plans/{planId}/override-commitment"), new { reason = " " }, Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var overridden = await PlanAsync(await manager.PostAsJsonAsync(Url(gym, $"member-plans/{planId}/override-commitment"), new { reason = "Injury, doctor's note" }, Ct));
        overridden.GetProperty("commitmentOverridden").GetBoolean().ShouldBeTrue();
        (await TestData.ScalarAsync<string>(Admin, "SELECT commitment_override_reason FROM billing.member_plans WHERE id = $1", planId)).ShouldBe("Injury, doctor's note");
        var overrideEntry = await AuditTrail.SingleAsync(Admin, gym.Gym, AuditActions.CommitmentOverridden);
        overrideEntry.Reason.ShouldBe("Injury, doctor's note");
        overrideEntry.OwnerOnly.ShouldBeTrue();

        (await PlanAsync(await member.PostAsJsonAsync(Url(gym, $"member-plans/{planId}/cancel"), new { }, Ct))).GetProperty("cancelAtPeriodEnd").GetBoolean().ShouldBeTrue();
        _stripe.CancelChanges.ShouldBeEmpty("a plan paid at the desk has no Stripe subscription");
    }

    [Fact]
    public async Task A_freeze_moves_the_end_date_and_blocks_entry_only_while_frozen()
    {
        var gym = await _world.DeskAsync(Ct);
        await TestData.ExecuteAsync(Admin, "UPDATE billing.plans SET max_freeze_days_per_year = 30 WHERE id = $1", gym.Monthly);
        await _world.SellAsync(gym, gym.Monthly, Ct);
        var member = Client(gym.MemberUserId);
        var plan = (await MyPlansAsync(member, gym))[0];
        var planId = plan.GetProperty("id").GetGuid();
        var end = plan.GetProperty("currentPeriodEnd").GetDateTimeOffset();
        plan.GetProperty("freezeDaysLeft").GetInt32().ShouldBe(30);

        var frozen = await PlanAsync(await member.PostAsJsonAsync(Url(gym, $"member-plans/{planId}/freeze"), Freeze(Today, Today.AddDays(4)), Ct));
        frozen.GetProperty("status").GetString().ShouldBe("Frozen");
        frozen.GetProperty("currentPeriodEnd").GetDateTimeOffset().ShouldBe(end.AddDays(5));
        frozen.GetProperty("freeze").GetProperty("days").GetInt32().ShouldBe(5);
        frozen.GetProperty("freezeDaysLeft").GetInt32().ShouldBe(25);
        (await CanEnterAsync(gym)).ShouldBeFalse();

        (await member.PostAsJsonAsync(Url(gym, $"member-plans/{planId}/freeze"), Freeze(Today.AddDays(6), Today.AddDays(7)), Ct))
            .ShouldBeProblem(HttpStatusCode.Conflict, "billing.freeze_exists");

        // Unfrozen on the day it started: every day comes back.
        var freezeId = frozen.GetProperty("freeze").GetProperty("id").GetGuid();
        var unfrozen = await PlanAsync(await member.DeleteAsync(Url(gym, $"member-plans/{planId}/freezes/{freezeId}"), Ct));
        unfrozen.GetProperty("status").GetString().ShouldBe("Active");
        unfrozen.GetProperty("currentPeriodEnd").GetDateTimeOffset().ShouldBe(end);
        unfrozen.GetProperty("freezeDaysLeft").GetInt32().ShouldBe(30);
        unfrozen.GetProperty("freeze").ValueKind.ShouldBe(JsonValueKind.Null);
        (await CanEnterAsync(gym)).ShouldBeTrue();

        (await member.PostAsJsonAsync(Url(gym, $"member-plans/{planId}/freeze"), Freeze(Today, Today.AddDays(30)), Ct)).ShouldBeProblem(HttpStatusCode.Conflict, "billing.freeze_limit");
        (await member.PostAsJsonAsync(Url(gym, $"member-plans/{planId}/freeze"), Freeze(Today.AddDays(-1), Today.AddDays(2)), Ct))
            .ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");

        // Someone else's plan doesn't exist for this member.
        var stranger = await _world.AccountAsync(Ct);
        await TestData.AddUserToGymAsync(Admin, gym.Gym, stranger, "Active", null, "Member");
        (await Client(stranger).PostAsJsonAsync(Url(gym, $"member-plans/{planId}/freeze"), Freeze(Today, Today), Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "billing.member_plan_not_found");
    }

    [Fact]
    public async Task Freezing_a_card_plan_moves_the_next_charge_on_Stripe()
    {
        var (gym, planId, subscription) = await CardPlanAsync(freezeDays: 30);
        var member = Client(gym.MemberUserId);
        var end = (await MyPlansAsync(member, gym))[0].GetProperty("currentPeriodEnd").GetDateTimeOffset();

        var frozen = await PlanAsync(await member.PostAsJsonAsync(Url(gym, $"member-plans/{planId}/freeze"), Freeze(Today.AddDays(1), Today.AddDays(10)), Ct));
        frozen.GetProperty("status").GetString().ShouldBe("Active", "the freeze starts tomorrow");
        _stripe.NextChargeMoves.ShouldBe([(subscription, end.AddDays(10))]);

        // Stripe answers a freeze with a zero "trial" invoice: nothing is recorded for it.
        await PaidAsync(gym, $"in_trial_{planId:N}", subscription, 0, DateTimeOffset.UtcNow, end.AddDays(10));
        (await member.GetFromJsonAsync<JsonElement>(Url(gym, "me/payments"), Ct)).GetProperty("items").GetArrayLength().ShouldBe(1);

        var freezeId = frozen.GetProperty("freeze").GetProperty("id").GetGuid();
        (await PlanAsync(await member.DeleteAsync(Url(gym, $"member-plans/{planId}/freezes/{freezeId}"), Ct))).GetProperty("currentPeriodEnd").GetDateTimeOffset().ShouldBe(end);
        _stripe.NextChargeMoves.Last().ShouldBe((subscription, end), "removed before it started: the charge moves back");
    }

    [Fact]
    public async Task A_failed_renewal_makes_the_plan_past_due_until_it_is_paid()
    {
        var (gym, _, subscription) = await CardPlanAsync();
        var member = Client(gym.MemberUserId);

        _stripe.Invoices[$"in_failed_{subscription}"] = new PaidInvoice($"in_failed_{subscription}", subscription, false, 0, "MKD", null, null, _stripe.Subscriptions[subscription].Metadata);
        await WebhookAsync(gym, "invoice.payment_failed", $"in_failed_{subscription}", "invoice", $"evt_failed_{subscription}");
        var overdue = (await MyPlansAsync(member, gym))[0];
        overdue.GetProperty("status").GetString().ShouldBe("PastDue");
        overdue.GetProperty("pastDueSince").ValueKind.ShouldNotBe(JsonValueKind.Null);

        var renewal = DateTimeOffset.UtcNow;
        await PaidAsync(gym, $"in_retry_{subscription}", subscription, 100_00, renewal, renewal.AddMonths(1));
        (await MyPlansAsync(member, gym))[0].GetProperty("status").GetString().ShouldBe("Active");
    }

    [Fact]
    public async Task A_new_card_becomes_the_default_of_the_members_card_plans()
    {
        var gym = await GymTakingCardsAsync();
        var member = Client(gym.MemberUserId);
        (await member.PostAsync(Url(gym, "me/payment-method"), null, Ct)).ShouldBeProblem(HttpStatusCode.Conflict, "billing.no_card_plan");

        var (_, _, subscription) = await CardPlanAsync(gym);
        var setup = await member.PostAsync(Url(gym, "me/payment-method"), null, Ct);
        setup.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await setup.Content.ReadFromJsonAsync<JsonElement>(Ct);
        body.GetProperty("stripeAccountRef").GetString().ShouldBe(Account(gym));
        var (setupRef, created) = _stripe.SetupIntents.Single();
        body.GetProperty("clientSecret").GetString().ShouldBe($"seti_secret_{setupRef}");

        // Saved for someone else's customer: ignored. For this member: their subscriptions switch to it.
        _stripe.SavedCards["seti_other"] = new SavedCard("seti_other", true, "cus_someone_else", "pm_other", created.Metadata);
        await WebhookAsync(gym, "setup_intent.succeeded", "seti_other", "setup_intent", "evt_seti_other");
        _stripe.SavedCards[setupRef] = new SavedCard(setupRef, true, created.Customer, "pm_new", created.Metadata);
        await WebhookAsync(gym, "setup_intent.succeeded", setupRef, "setup_intent", $"evt_{setupRef}");

        var used = _stripe.CardsUsed.ShouldHaveSingleItem();
        used.PaymentMethod.ShouldBe("pm_new");
        used.Subscriptions.ShouldBe([subscription]);
    }

    [Fact]
    public async Task Refunds_give_money_back_by_cash_or_card_and_leave_the_plan_running()
    {
        var gym = await GymTakingCardsAsync();
        await _world.SellAsync(gym, gym.DayPass, Ct); // 100 MKD in cash
        var manager = Client((await TestData.AddPersonAsync(Admin, gym.Gym, roles: ["Manager"])).UserId);
        var cash = (await manager.GetFromJsonAsync<JsonElement>(Url(gym, $"payments?gymUserId={gym.MemberGymUserId}"), Ct)).GetProperty("items")[0].GetProperty("payment").GetProperty("id").GetGuid();

        (await RefundAsync(Client(gym.DeskUserId), gym, cash, new { })).StatusCode.ShouldBe(HttpStatusCode.Forbidden, "front desk can't refund");
        var part = await PaymentAsync(await RefundAsync(manager, gym, cash, new { amount = new { amount = 30_00, currency = "MKD" }, reason = "Left early" }));
        part.GetProperty("status").GetString().ShouldBe("PartiallyRefunded");
        part.GetProperty("refundedAmount").GetProperty("amount").GetInt64().ShouldBe(30_00);
        (await RefundAsync(manager, gym, cash, new { amount = new { amount = 80_00, currency = "MKD" } })).ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");
        (await PaymentAsync(await RefundAsync(manager, gym, cash, new { }))).GetProperty("status").GetString().ShouldBe("Refunded", "no amount = the rest");
        (await RefundAsync(manager, gym, cash, new { })).ShouldBeProblem(HttpStatusCode.Conflict, "billing.cant_refund");
        var refunds = await AuditTrail.OfAsync(Admin, gym.Gym, AuditActions.PaymentRefunded);
        refunds.Count.ShouldBe(2, "the refused refunds left no entry");
        refunds[0].Reason.ShouldBe("Left early");
        refunds[0].Before!.Value.GetProperty("refunded").GetProperty("amount").GetInt64().ShouldBe(0);
        refunds[0].After!.Value.GetProperty("refunded").GetProperty("amount").GetInt64().ShouldBe(30_00);
        refunds.ShouldAllBe(r => r.OwnerOnly && r.EntityId == cash);
        (await MyPlansAsync(Client(gym.MemberUserId), gym))[0].GetProperty("status").GetString().ShouldBe("Active", "a refund doesn't cancel the plan");

        // A card payment is refunded through Stripe, once per Idempotency-Key.
        await CardPlanAsync(gym);
        var card = (await Client(gym.MemberUserId).GetFromJsonAsync<JsonElement>(Url(gym, "me/payments"), Ct)).GetProperty("items").EnumerateArray()
            .First(p => p.GetProperty("method").GetString() == "Card").GetProperty("id").GetGuid();
        var key = Guid.NewGuid().ToString();
        (await RefundAsync(manager, gym, card, new { amount = new { amount = 50_00, currency = "MKD" } }, key)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await RefundAsync(manager, gym, card, new { amount = new { amount = 50_00, currency = "MKD" } }, key)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var refund = _stripe.Refunds.ShouldHaveSingleItem();
        refund.Invoice.ShouldStartWith("in_first_");
        refund.Amount.ShouldBe(50_00L);
        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM billing.payment_refunds WHERE payment_id = $1", card)).ShouldBe(1);
    }

    [Fact]
    public async Task Two_refunds_at_the_same_moment_never_give_back_more_than_was_paid()
    {
        var gym = await _world.DeskAsync(Ct);
        await _world.SellAsync(gym, gym.DayPass, Ct);
        var manager = Client((await TestData.AddPersonAsync(Admin, gym.Gym, roles: ["Manager"])).UserId);
        var payment = (await manager.GetFromJsonAsync<JsonElement>(Url(gym, $"payments?gymUserId={gym.MemberGymUserId}"), Ct)).GetProperty("items")[0].GetProperty("payment").GetProperty("id").GetGuid();

        var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => RefundAsync(manager, gym, payment, new { })));

        answers.Count(a => a.StatusCode == HttpStatusCode.OK).ShouldBe(1);
        answers.Count(a => a.StatusCode == HttpStatusCode.Conflict).ShouldBe(3);
        (await TestData.ScalarAsync<long>(Admin, "SELECT sum(amount_amount)::bigint FROM billing.payment_refunds WHERE payment_id = $1", payment)).ShouldBe(100_00);
    }

    private static object Freeze(DateOnly from, DateOnly to) =>
        new { startsOn = from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), endsOn = to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };

    private async Task<CheckInWorld.Desk> GymTakingCardsAsync()
    {
        var gym = await _world.DeskAsync(Ct);
        await TestData.ExecuteAsync(Admin,
            "INSERT INTO billing.gym_payment_accounts (gym_id, stripe_account_ref, charges_enabled, payouts_enabled, details_submitted, created_at, updated_at) VALUES ($1, $2, true, true, true, now(), now())",
            gym.Gym, Account(gym));
        return gym;
    }

    private async Task<(CheckInWorld.Desk Gym, Guid PlanId, string Subscription)> CardPlanAsync(int freezeDays = 0) => await CardPlanAsync(await GymTakingCardsAsync(), freezeDays);

    /// <summary>The member buys Monthly by card and Stripe's first invoice.paid activates it.</summary>
    private async Task<(CheckInWorld.Desk Gym, Guid PlanId, string Subscription)> CardPlanAsync(CheckInWorld.Desk gym, int freezeDays = 0)
    {
        await TestData.ExecuteAsync(Admin, "UPDATE billing.plans SET max_freeze_days_per_year = $2 WHERE id = $1", gym.Monthly, freezeDays);
        var request = new HttpRequestMessage(HttpMethod.Post, Url(gym, $"plans/{gym.Monthly}/purchase"));
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var planId = (await (await Client(gym.MemberUserId).SendAsync(request, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("memberPlanId").GetGuid();
        var subscription = _stripe.Subscriptions.Single(s => s.Value.Metadata["member_plan_id"] == planId.ToString()).Key;
        var start = DateTimeOffset.UtcNow.AddMinutes(-1);
        await PaidAsync(gym, $"in_first_{planId:N}", subscription, 100_00, start, start.AddMonths(1));
        return (gym, planId, subscription);
    }

    private Task PaidAsync(CheckInWorld.Desk gym, string invoiceRef, string subscription, long amount, DateTimeOffset start, DateTimeOffset end)
    {
        _stripe.Invoices[invoiceRef] = new PaidInvoice(invoiceRef, subscription, true, amount, "MKD", start, end, _stripe.Subscriptions[subscription].Metadata);
        return WebhookAsync(gym, "invoice.paid", invoiceRef, "invoice", $"evt_{invoiceRef}_{subscription}");
    }

    /// <summary>A signed Stripe event for the gym's connected account, then one inbox run.</summary>
    private async Task WebhookAsync(CheckInWorld.Desk gym, string type, string objectRef, string objectType, string eventId)
    {
        var payload = JsonSerializer.Serialize(new
        {
            id = eventId,
            @object = "event",
            type,
            account = Account(gym),
            created = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            livemode = false,
            data = new { @object = new { id = objectRef, @object = objectType } },
        });
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/stripe") { Content = new StringContent(payload, Encoding.UTF8, "application/json") };
        request.Headers.Add("Stripe-Signature", EventUtility.GenerateSignatureHeader(payload, WebhookSecret));
        (await _api.CreateClient().SendAsync(request, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        await _api.Services.GetRequiredService<InboxProcessor>().ProcessBatchAsync(Ct);
    }

    private Task<HttpResponseMessage> RefundAsync(HttpClient client, CheckInWorld.Desk gym, Guid paymentId, object body, string? key = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Url(gym, $"payments/{paymentId}/refund")) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        return client.SendAsync(request, Ct);
    }

    private async Task<bool> CanEnterAsync(CheckInWorld.Desk gym) =>
        (await Client(gym.DeskUserId).GetFromJsonAsync<JsonElement>(Url(gym, $"members/{gym.MemberGymUserId}/checkin-status?locationId={gym.Location}"), Ct))
            .GetProperty("canEnter").GetBoolean();

    private async Task<JsonElement> MyPlansAsync(HttpClient client, CheckInWorld.Desk gym) => await client.GetFromJsonAsync<JsonElement>(Url(gym, "me/plans"), Ct);

    private async Task<JsonElement> PlanAsync(HttpResponseMessage response)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private Task<JsonElement> PaymentAsync(HttpResponseMessage response) => PlanAsync(response);

    private static string Url(CheckInWorld.Desk gym, string path) => $"/api/v1/gyms/{gym.Gym}/{path}";

    private static string Account(CheckInWorld.Desk gym) => $"acct_{gym.Gym:N}";

    private HttpClient Client(Guid userId)
    {
        var client = _api.CreateClient();
        client.DefaultRequestHeaders.Add(TestLogin.Header, userId.ToString());
        return client;
    }
}
