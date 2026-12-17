using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LiftArena.Billing.Domain;
using LiftArena.Billing.Persistence;
using LiftArena.Identity.Contracts;
using LiftArena.Notifications.Email.Sending;
using LiftArena.SharedKernel.Auditing;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.IntegrationTests;

/// <summary>#33: selling at the desk, joining fees, renewals, Idempotency-Key, the payments list and the receipt email.</summary>
[Collection(OutboxCollection.Name)]
public sealed class DeskSalesTests(DatabaseFixture fixture) : IAsyncLifetime
{
    private readonly CapturingSender _emails = new();
    private WebApplicationFactory<Program> _api = null!;

    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _api = fixture.Api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(_emails);
            services.AddTransient<IEmailSender>(sp => sp.GetRequiredService<CapturingSender>());
        }));
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => _api.DisposeAsync();

    [Fact]
    public async Task The_desk_sells_an_offer_for_cash_with_the_joining_fee_and_the_member_gets_a_receipt()
    {
        var shop = await ShopAsync(joiningFee: 500);
        var response = await SellAsync(shop, shop.Monthly, "Cash");

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        var sale = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        sale.GetProperty("total").GetProperty("amount").GetInt64().ShouldBe(230000, "1,800 + 500 joining fee");
        sale.GetProperty("payments").EnumerateArray().Select(p => p.GetProperty("kind").GetString()).ShouldBe(["Plan", "JoiningFee"]);
        sale.GetProperty("plan").GetProperty("status").GetString().ShouldBe("Active");
        var recorded = await AuditTrail.OfAsync(Admin, shop.Gym, AuditActions.PaymentRecorded);
        recorded.Select(r => r.After!.Value.GetProperty("kind").GetString()).ShouldBe(["Plan", "JoiningFee"], ignoreOrder: true); // same millisecond: ID order not fixed
        recorded.ShouldAllBe(r => r.SubjectGymUserId == shop.MemberGymUserId && r.OwnerOnly);
        recorded.ShouldAllBe(r => r.After!.Value.GetProperty("method").GetString() == "Cash");

        var mine = await Client(shop.MemberUserId).GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{shop.Gym}/me/plans", Ct);
        mine.GetArrayLength().ShouldBe(1);

        await DrainOutboxAsync();
        var receipt = _emails.Sent.Single(e => e.To == shop.MemberEmail);
        receipt.Text.ShouldContain("Monthly");
        receipt.Text.ShouldContain("2,300.00"); // total, English
    }

    [Fact]
    public async Task The_same_Idempotency_Key_sells_once_and_replays_the_first_answer()
    {
        var shop = await ShopAsync();
        var key = Guid.NewGuid().ToString();

        var first = await SellAsync(shop, shop.Monthly, "Cash", key: key);
        var again = await SellAsync(shop, shop.Monthly, "Cash", key: key);

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        again.StatusCode.ShouldBe(HttpStatusCode.Created);
        again.Headers.GetValues("Idempotent-Replayed").ShouldBe(["true"]);
        again.Headers.Location.ShouldBe(first.Headers.Location);
        (await again.Content.ReadAsStringAsync(Ct)).ShouldBe(await first.Content.ReadAsStringAsync(Ct));
        (await PlansOfAsync(shop)).ShouldBe(1, "sold once");

        (await SellAsync(shop, shop.Monthly, "BankTransfer", key: key)).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "common.idempotency_key_reused");
        (await SellAsync(shop, shop.Monthly, "Cash", key: "")).ShouldBeProblem(HttpStatusCode.BadRequest, "common.idempotency_key_required");
    }

    [Fact]
    public async Task A_refused_sale_doesnt_keep_the_key_so_the_desk_can_fix_it_and_retry()
    {
        var shop = await ShopAsync();
        var key = Guid.NewGuid().ToString();
        await SellAsync(shop, shop.Monthly, "Cash");

        (await SellAsync(shop, shop.Monthly, "Cash", key: key)).ShouldBeProblem(HttpStatusCode.Conflict, "billing.plan_already_active");

        // The same key for a different, valid request works: the refusal wasn't remembered.
        (await SellAsync(shop, shop.DayPass, "Cash", key: key)).StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task A_running_offer_is_renewed_not_sold_twice_but_the_next_one_can_be_presold()
    {
        var shop = await ShopAsync();
        await SellAsync(shop, shop.Monthly, "Cash");

        (await SellAsync(shop, shop.Monthly, "Cash")).ShouldBeProblem(HttpStatusCode.Conflict, "billing.plan_already_active");

        var nextMonth = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(1).AddDays(2));
        (await SellAsync(shop, shop.Monthly, "Cash", startsOn: nextMonth)).StatusCode.ShouldBe(HttpStatusCode.Created, "starts after the current one ends");
    }

    [Fact]
    public async Task The_joining_fee_is_charged_only_the_first_time_this_offer_is_bought()
    {
        var shop = await ShopAsync(joiningFee: 500);
        await SellAsync(shop, shop.Monthly, "Cash");
        await ExpireAllAsync(shop);

        var second = await (await SellAsync(shop, shop.Monthly, "Cash")).Content.ReadFromJsonAsync<JsonElement>(Ct);

        second.GetProperty("payments").GetArrayLength().ShouldBe(1);
        second.GetProperty("total").GetProperty("amount").GetInt64().ShouldBe(180000);
    }

    [Fact]
    public async Task Renewing_extends_from_the_current_end_at_the_price_the_member_bought_at()
    {
        var shop = await ShopAsync();
        var sale = await (await SellAsync(shop, shop.Monthly, "Cash")).Content.ReadFromJsonAsync<JsonElement>(Ct);
        var memberPlan = sale.GetProperty("plan").GetProperty("id").GetGuid();
        var end = sale.GetProperty("plan").GetProperty("currentPeriodEnd").GetDateTimeOffset();
        await TestData.ExecuteAsync(Admin, "UPDATE billing.plans SET price_amount = 250000 WHERE id = $1", shop.Monthly); // the offer got more expensive

        var renewed = await RenewAsync(shop, memberPlan, "BankTransfer");

        renewed.StatusCode.ShouldBe(HttpStatusCode.OK, await renewed.Content.ReadAsStringAsync(Ct));
        var body = await renewed.Content.ReadFromJsonAsync<JsonElement>(Ct);
        body.GetProperty("plan").GetProperty("currentPeriodStart").GetDateTimeOffset().ShouldBe(end, TimeSpan.FromSeconds(1));
        body.GetProperty("total").GetProperty("amount").GetInt64().ShouldBe(180000, "the member keeps their price");
    }

    [Fact]
    public async Task One_time_offers_arent_renewed_at_the_desk()
    {
        var shop = await ShopAsync();
        var sale = await (await SellAsync(shop, shop.DayPass, "Cash")).Content.ReadFromJsonAsync<JsonElement>(Ct);

        (await RenewAsync(shop, sale.GetProperty("plan").GetProperty("id").GetGuid(), "Cash")).ShouldBeProblem(HttpStatusCode.Conflict, "billing.cant_renew");
    }

    [Fact]
    public async Task Cards_past_start_dates_suspended_members_and_trainers_are_refused()
    {
        var shop = await ShopAsync();
        var card = await SellAsync(shop, shop.Monthly, "Card");
        card.ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");
        (await card.Content.ReadAsStringAsync(Ct)).ShouldContain("billing.method_invalid");

        var past = await SellAsync(shop, shop.Monthly, "Cash", startsOn: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-3)));
        (await past.Content.ReadAsStringAsync(Ct)).ShouldContain("billing.start_invalid");

        var trainer = await TestData.AddPersonAsync(Admin, shop.Gym, roles: ["Trainer"]);
        (await SellAsync(shop, shop.Monthly, "Cash", as_: trainer.UserId)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        await TestData.ExecuteAsync(Admin, "UPDATE tenancy.gym_users SET status = 'Suspended' WHERE id = $1", shop.MemberGymUserId);
        (await SellAsync(shop, shop.Monthly, "Cash")).ShouldBeProblem(HttpStatusCode.Conflict, "billing.member_suspended");
    }

    [Fact]
    public async Task The_payments_list_shows_who_paid_and_who_took_it_newest_first()
    {
        var shop = await ShopAsync();
        await SellAsync(shop, shop.DayPass, "Cash");
        await SellAsync(shop, shop.Monthly, "BankTransfer");

        var page = await Client(shop.DeskUserId).GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{shop.Gym}/payments", Ct);

        page.GetProperty("totalCount").GetInt32().ShouldBe(2);
        var newest = page.GetProperty("items")[0];
        newest.GetProperty("payment").GetProperty("method").GetString().ShouldBe("BankTransfer");
        newest.GetProperty("memberName").GetString().ShouldBe("Ana Petrovska");
        newest.GetProperty("recordedByName").GetString().ShouldBe("Desk Person");

        var filtered = await Client(shop.DeskUserId).GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{shop.Gym}/payments?gymUserId={Guid.CreateVersion7()}", Ct);
        filtered.GetProperty("totalCount").GetInt32().ShouldBe(0);
    }

    private sealed record Shop(Guid Gym, Guid DeskUserId, Guid MemberGymUserId, Guid MemberUserId, string MemberEmail, Guid Monthly, Guid DayPass);

    private async Task<Shop> ShopAsync(long joiningFee = 0)
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var desk = await AccountAsync("Desk", "Person");
        await TestData.AddUserToGymAsync(Admin, gym, desk.Id, "Active", null, "FrontDesk");
        var member = await AccountAsync("Ana", "Petrovska");
        var memberGymUser = await TestData.AddUserToGymAsync(Admin, gym, member.Id, "Active", null, "Member");

        await using var scope = _api.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gym);
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
        var access = Service.Create(gym, "Gym access", ServiceKind.Access, null, false, null, false);
        PlanDetails Offer(string name, long denars, BillingType type, int? days, long fee) => new(
            name, null, new Money(denars * 100, "MKD"), type, type == BillingType.Recurring ? BillingInterval.Month : null, days,
            LocationAccess.AllLocations, [], 0, 0, new Money(fee * 100, "MKD"), [new EntitlementDetails(access.Id, AllowanceType.Unlimited, null, null)]);
        var monthly = Plan.Create(gym, Offer("Monthly", 1_800, BillingType.Recurring, null, joiningFee));
        var dayPass = Plan.Create(gym, Offer("Day pass", 300, BillingType.OneTime, 1, 0));
        db.AddRange(access, monthly, dayPass);
        await db.SaveChangesAsync(Ct);
        return new Shop(gym, desk.Id, memberGymUser, member.Id, member.Email, monthly.Id, dayPass.Id);
    }

    private async Task<(Guid Id, string Email)> AccountAsync(string first, string last)
    {
        var email = $"{first.ToLowerInvariant()}-{Guid.NewGuid():N}@example.com";
        var identity = _api.Services.CreateScope().ServiceProvider.GetRequiredService<IIdentityApi>();
        var id = await identity.CreateConfirmedAccountAsync(new NewAccount(
            email, "correct horse battery", first, last, "+38970123456", new DateOnly(1995, 4, 12), "Female", "en", "Marko", "+38970999888"), Ct);
        return (id!.Value, email);
    }

    private Task<HttpResponseMessage> SellAsync(Shop shop, Guid planId, string method, string? key = null, DateOnly? startsOn = null, Guid? as_ = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/gyms/{shop.Gym}/members/{shop.MemberGymUserId}/plans")
        {
            Content = JsonContent.Create(new { planId, method, startsOn }),
        };
        if (key != "")
        {
            request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        }

        return Client(as_ ?? shop.DeskUserId).SendAsync(request, Ct);
    }

    private Task<HttpResponseMessage> RenewAsync(Shop shop, Guid memberPlanId, string method)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/gyms/{shop.Gym}/member-plans/{memberPlanId}/renew") { Content = JsonContent.Create(new { method }) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        return Client(shop.DeskUserId).SendAsync(request, Ct);
    }

    private HttpClient Client(Guid userId)
    {
        var client = _api.CreateClient();
        client.DefaultRequestHeaders.Add(TestLogin.Header, userId.ToString());
        return client;
    }

    private async Task<int> PlansOfAsync(Shop shop)
    {
        await using var scope = _api.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(shop.Gym);
        return await scope.ServiceProvider.GetRequiredService<BillingDbContext>().MemberPlans.CountAsync(m => m.GymUserId == shop.MemberGymUserId, Ct);
    }

    private Task ExpireAllAsync(Shop shop) =>
        TestData.ExecuteAsync(Admin, "UPDATE billing.member_plans SET current_period_end = now() - interval '1 day' WHERE gym_user_id = $1", shop.MemberGymUserId);

    private async Task DrainOutboxAsync()
    {
        var outbox = _api.Services.GetRequiredService<OutboxProcessor>();
        while (await outbox.ProcessBatchAsync(Ct) > 0)
        {
        }
    }
}
