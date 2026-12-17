using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using LiftArena.Billing.Domain;
using LiftArena.Billing.Payments.Stripe;
using LiftArena.Billing.Persistence;
using LiftArena.SharedKernel.Auditing;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Stripe;
using Plan = LiftArena.Billing.Domain.Plan;
using Service = LiftArena.Billing.Domain.Service;

namespace LiftArena.IntegrationTests;

/// <summary>#37: choosing a trainer for semi-personal training, the trainer's limit, and the assignment once paid.</summary>
[Collection(OutboxCollection.Name)]
public sealed class SemiPersonalTests(DatabaseFixture fixture) : IAsyncLifetime
{
    private const string WebhookSecret = "whsec_semi_personal_tests";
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
    public async Task The_desk_must_choose_a_trainer_and_the_assignment_starts_with_the_sale()
    {
        var (gym, offer, trainer) = await GymWithTrainerAsync();
        var desk = Client(gym.DeskUserId);

        (await SellAsync(desk, gym, gym.MemberGymUserId, offer, null)).ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");
        (await SellAsync(desk, gym, gym.MemberGymUserId, offer, gym.DeskGymUserId)).ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed"); // not a trainer
        var sold = await SellAsync(desk, gym, gym.MemberGymUserId, offer, trainer);
        sold.StatusCode.ShouldBe(HttpStatusCode.Created);
        var plan = (await sold.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("plan");
        plan.GetProperty("trainerGymUserId").GetGuid().ShouldBe(trainer);
        plan.GetProperty("trainerName").GetString().ShouldBe("Ana Petrovska");

        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM billing.trainer_assignments WHERE trainer_gym_user_id = $1 AND member_gym_user_id = $2", trainer, gym.MemberGymUserId))
            .ShouldBe(1);
        var listed = (await TrainersAsync(Client(gym.MemberUserId), gym)).EnumerateArray().Single();
        (listed.GetProperty("clients").GetInt32(), listed.GetProperty("maxClients").GetInt32(), listed.GetProperty("available").GetBoolean()).ShouldBe((1, 15, true));

        // An offer without semi-personal training needs no trainer.
        (await SellAsync(desk, gym, gym.MemberGymUserId, gym.Monthly, null)).StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task A_full_trainer_takes_no_new_members()
    {
        var (gym, offer, trainer) = await GymWithTrainerAsync();
        (await Client(gym.DeskUserId).PutAsJsonAsync($"/api/v1/gyms/{gym.Gym}/staff/{trainer}/client-limit", new { maxSemiPersonalClients = 1 }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden, "front desk doesn't set limits");
        var manager = Client((await TestData.AddPersonAsync(Admin, gym.Gym, roles: ["Manager"])).UserId);
        var profile = await manager.PutAsJsonAsync($"/api/v1/gyms/{gym.Gym}/staff/{trainer}/client-limit", new { maxSemiPersonalClients = 1 }, Ct);
        profile.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await profile.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("maxSemiPersonalClients").GetInt32().ShouldBe(1);

        await SellAsync(Client(gym.DeskUserId), gym, gym.MemberGymUserId, offer, trainer);
        var second = await MemberAsync(gym);
        (await SellAsync(Client(gym.DeskUserId), gym, second, offer, trainer)).ShouldBeProblem(HttpStatusCode.Conflict, "billing.trainer_full");
        (await TrainersAsync(Client(gym.MemberUserId), gym)).EnumerateArray().Single().GetProperty("available").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task Two_sales_at_once_cant_both_take_the_last_place()
    {
        var (gym, offer, trainer) = await GymWithTrainerAsync();
        await TestData.ExecuteAsync(Admin,
            "INSERT INTO tenancy.staff_profiles (gym_user_id, gym_id, max_semi_personal_clients, created_at, updated_at) VALUES ($1, $2, 1, now(), now())", trainer, gym.Gym);
        var members = new[] { await MemberAsync(gym), await MemberAsync(gym), await MemberAsync(gym), await MemberAsync(gym) };

        var answers = await Task.WhenAll(members.Select(m => SellAsync(Client(gym.DeskUserId), gym, m, offer, trainer)));

        answers.Count(a => a.StatusCode == HttpStatusCode.Created).ShouldBe(1);
        answers.Count(a => a.StatusCode == HttpStatusCode.Conflict).ShouldBe(3);
    }

    [Fact]
    public async Task A_card_purchase_holds_the_place_and_the_assignment_starts_once_Stripe_says_paid()
    {
        var (gym, offer, trainer) = await GymWithTrainerAsync();
        await TestData.ExecuteAsync(Admin,
            "INSERT INTO billing.gym_payment_accounts (gym_id, stripe_account_ref, charges_enabled, payouts_enabled, details_submitted, created_at, updated_at) VALUES ($1, $2, true, true, true, now(), now())",
            gym.Gym, Account(gym));
        var member = Client(gym.MemberUserId);

        (await PurchaseAsync(member, gym, offer, null)).ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");
        (await PurchaseAsync(member, gym, offer, trainer)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await TrainersAsync(member, gym)).EnumerateArray().Single().GetProperty("clients").GetInt32().ShouldBe(1, "a checkout in progress holds the place");
        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM billing.trainer_assignments WHERE trainer_gym_user_id = $1", trainer)).ShouldBe(0, "not paid yet");

        var (subscription, sub) = _stripe.Subscriptions.Single();
        var start = DateTimeOffset.UtcNow.AddMinutes(-1);
        _stripe.Invoices[$"in_{subscription}"] = new PaidInvoice($"in_{subscription}", subscription, true, 3000_00, "MKD", start, start.AddMonths(1), sub.Metadata);
        await WebhookAsync(gym, "invoice.paid", $"in_{subscription}", "invoice", $"evt_paid_{subscription}");
        await WebhookAsync(gym, "invoice.paid", $"in_{subscription}", "invoice", $"evt_paid_again_{subscription}");
        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM billing.trainer_assignments WHERE trainer_gym_user_id = $1", trainer)).ShouldBe(1);
        (await TrainersAsync(member, gym)).EnumerateArray().Single().GetProperty("clients").GetInt32().ShouldBe(1);

        // Stripe ends the subscription: the trainer's place frees up.
        _stripe.SubscriptionStates[subscription] = new SubscriptionState(subscription, "canceled", sub.Metadata);
        await WebhookAsync(gym, "customer.subscription.deleted", subscription, "subscription", $"evt_deleted_{subscription}");
        (await TrainersAsync(member, gym)).EnumerateArray().Single().GetProperty("clients").GetInt32().ShouldBe(0);
        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM billing.trainer_assignments WHERE trainer_gym_user_id = $1 AND ends_at IS NOT NULL", trainer)).ShouldBe(1);
    }

    [Fact]
    public async Task Members_change_trainer_at_renewal_with_the_new_trainers_limit_checked_for_that_day()
    {
        var (gym, offer, marko) = await GymWithTrainerAsync();
        var desk = Client(gym.DeskUserId);
        async Task<Guid> Trainer()
        {
            var id = await TestData.AddUserToGymAsync(Admin, gym.Gym, await _world.AccountAsync(Ct), "Active", null, "Trainer");
            return id;
        }

        var (elena, ivan) = (await Trainer(), await Trainer());
        var owner = Client((await TestData.AddPersonAsync(Admin, gym.Gym, roles: ["Owner"])).UserId);
        (await owner.PutAsJsonAsync($"/api/v1/gyms/{gym.Gym}/staff/{elena}/client-limit", new { maxSemiPersonalClients = 2 }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        async Task<(Guid GymUserId, HttpClient Client, Guid Plan)> Member(Guid trainer)
        {
            var user = await _world.AccountAsync(Ct);
            var gymUser = await TestData.AddUserToGymAsync(Admin, gym.Gym, user, "Active", null, "Member");
            (await SellAsync(desk, gym, gymUser, offer, trainer)).StatusCode.ShouldBe(HttpStatusCode.Created);
            var plan = await TestData.ScalarAsync<Guid>(Admin, "SELECT id FROM billing.member_plans WHERE gym_user_id = $1", gymUser);
            return (gymUser, Client(user), plan);
        }

        var ana = await Member(marko);
        var bojan = await Member(elena);
        var carl = await Member(ivan);
        string Url(Guid plan, string action) => $"/api/v1/gyms/{gym.Gym}/member-plans/{plan}/{action}";

        // Ana takes Elena's second place from the renewal; Carl then finds her full on that day (future changes count).
        var scheduled = await ana.Client.PostAsJsonAsync(Url(ana.Plan, "trainer-change"), new { trainerGymUserId = elena }, Ct);
        scheduled.StatusCode.ShouldBe(HttpStatusCode.OK, await scheduled.Content.ReadAsStringAsync(Ct));
        var plan = await scheduled.Content.ReadFromJsonAsync<JsonElement>(Ct);
        plan.GetProperty("trainerGymUserId").GetGuid().ShouldBe(marko, "until the renewal she stays with Marko");
        plan.GetProperty("nextTrainerGymUserId").GetGuid().ShouldBe(elena);
        plan.GetProperty("trainerChangesAt").GetDateTimeOffset().ShouldBe(plan.GetProperty("currentPeriodEnd").GetDateTimeOffset());
        (await ana.Client.PostAsJsonAsync(Url(ana.Plan, "trainer-change"), new { trainerGymUserId = ivan }, Ct)).ShouldBeProblem(HttpStatusCode.Conflict, "billing.trainer_change_pending");
        (await carl.Client.PostAsJsonAsync(Url(carl.Plan, "trainer-change"), new { trainerGymUserId = elena }, Ct)).ShouldBeProblem(HttpStatusCode.Conflict, "billing.trainer_full");
        (await carl.Client.PostAsJsonAsync(Url(carl.Plan, "trainer-change"), new { trainerGymUserId = ivan }, Ct)).ShouldBeProblem(HttpStatusCode.Conflict, "billing.same_trainer");
        (await bojan.Client.PostAsJsonAsync(Url(ana.Plan, "trainer-change"), new { trainerGymUserId = ivan }, Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "billing.member_plan_not_found");

        // Ana changes her mind: Elena's place on that day is free again.
        var kept = await (await ana.Client.DeleteAsync(new Uri(Url(ana.Plan, "trainer-change"), UriKind.Relative), Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        kept.GetProperty("nextTrainerGymUserId").ValueKind.ShouldBe(JsonValueKind.Null);
        (await carl.Client.PostAsJsonAsync(Url(carl.Plan, "trainer-change"), new { trainerGymUserId = elena }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        // Carl cancels his membership at the period end: no renewal, so no new trainer.
        (await carl.Client.PostAsJsonAsync(Url(carl.Plan, "cancel"), new { }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var carlsPlan = await carl.Client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym.Gym}/member-plans/{carl.Plan}", Ct);
        carlsPlan.GetProperty("nextTrainerGymUserId").ValueKind.ShouldBe(JsonValueKind.Null);
        (await carl.Client.PostAsJsonAsync(Url(carl.Plan, "trainer-change"), new { trainerGymUserId = elena }, Ct)).ShouldBeProblem(HttpStatusCode.Conflict, "billing.plan_not_renewing");

        // A manager moves Bojan to Marko at once, with a reason.
        (await desk.PostAsJsonAsync(Url(bojan.Plan, "reassign-trainer"), new { trainerGymUserId = marko, reason = "Elena left" }, Ct)).ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");
        (await owner.PostAsJsonAsync(Url(bojan.Plan, "reassign-trainer"), new { trainerGymUserId = marko, reason = " " }, Ct)).ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");
        var moved = await owner.PostAsJsonAsync(Url(bojan.Plan, "reassign-trainer"), new { trainerGymUserId = marko, reason = "Elena left" }, Ct);
        moved.StatusCode.ShouldBe(HttpStatusCode.OK, await moved.Content.ReadAsStringAsync(Ct));
        (await moved.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("trainerGymUserId").GetGuid().ShouldBe(marko);
        (await TestData.ScalarAsync<string>(Admin, "SELECT assign_reason FROM billing.trainer_assignments WHERE member_plan_id = $1 AND ends_at IS NULL", bojan.Plan)).ShouldBe("Elena left");
        var reassigned = await AuditTrail.SingleAsync(Admin, gym.Gym, AuditActions.TrainerReassigned);
        reassigned.Reason.ShouldBe("Elena left");
        reassigned.EntityId.ShouldBe(bojan.Plan);

        var events = await TestData.ScalarAsync<long>(Admin,
            "SELECT count(*) FROM billing.outbox_messages WHERE tenant_gym_id = $1 AND type IN ('billing.trainer_change_scheduled', 'billing.trainer_change_cancelled', 'billing.trainer_reassigned')", gym.Gym);
        events.ShouldBe(5, "2 scheduled, 2 cancelled (Ana, Carl's cancellation), 1 reassigned");
    }

    /// <summary>The check-in world's gym plus a semi-personal service, an offer "Monthly with trainer" and a trainer with a real account.</summary>
    private async Task<(CheckInWorld.Desk Gym, Guid Offer, Guid Trainer)> GymWithTrainerAsync()
    {
        var gym = await _world.DeskAsync(Ct);
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gym.Gym);
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
        var semi = Service.Create(gym.Gym, "Training with a trainer", ServiceKind.SemiPersonal, null, false, null, false);
        var offer = Plan.Create(gym.Gym, new PlanDetails(
            "Monthly with trainer", null, new Money(3000_00, "MKD"), BillingType.Recurring, BillingInterval.Month, null, LocationAccess.AllLocations, [], 0, 0, new Money(0, "MKD"),
            [new EntitlementDetails(semi.Id, AllowanceType.Unlimited, null, null)]));
        db.AddRange(semi, offer);
        await db.SaveChangesAsync(Ct);

        var trainerUser = await _world.AccountAsync(Ct);
        var trainer = await TestData.AddUserToGymAsync(Admin, gym.Gym, trainerUser, "Active", null, "Trainer");
        return (gym, offer.Id, trainer);
    }

    private async Task<Guid> MemberAsync(CheckInWorld.Desk gym) =>
        await TestData.AddUserToGymAsync(Admin, gym.Gym, await _world.AccountAsync(Ct), "Active", null, "Member");

    private Task<HttpResponseMessage> SellAsync(HttpClient desk, CheckInWorld.Desk gym, Guid member, Guid planId, Guid? trainer)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/gyms/{gym.Gym}/members/{member}/plans")
        {
            Content = JsonContent.Create(new { planId, method = "Cash", trainerGymUserId = trainer }),
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        return desk.SendAsync(request, Ct);
    }

    private Task<HttpResponseMessage> PurchaseAsync(HttpClient member, CheckInWorld.Desk gym, Guid planId, Guid? trainer)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/gyms/{gym.Gym}/plans/{planId}/purchase") { Content = JsonContent.Create(new { trainerGymUserId = trainer }) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        return member.SendAsync(request, Ct);
    }

    private async Task<JsonElement> TrainersAsync(HttpClient client, CheckInWorld.Desk gym) =>
        await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym.Gym}/trainers", Ct);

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

    private static string Account(CheckInWorld.Desk gym) => $"acct_{gym.Gym:N}";

    private HttpClient Client(Guid userId)
    {
        var client = _api.CreateClient();
        client.DefaultRequestHeaders.Add(TestLogin.Header, userId.ToString());
        return client;
    }
}
