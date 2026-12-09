using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LiftArena.Billing.Contracts;
using LiftArena.Billing.Domain;
using LiftArena.Billing.Persistence;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.IntegrationTests;

/// <summary>#32 against the real database: recording uses under concurrency, retries, refunds, and the plan endpoints.</summary>
public class MemberPlanTests(DatabaseFixture fixture)
{
    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Two_scans_at_the_same_moment_cant_both_spend_the_last_visit()
    {
        var (gym, location, member, service, _) = await PackageAsync(visits: 1);

        var attempts = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => InGymAsync(gym, api =>
            api.RecordUsageAsync(member.GymUserId, service, location, DateTimeOffset.UtcNow, "CheckIn", Guid.CreateVersion7(), Ct))));

        attempts.Count(a => a.Allowed).ShouldBe(1);
        attempts.Where(a => !a.Allowed).ShouldAllBe(a => a.Denial == UsageDenial.AllowanceUsedUp);
        (await LedgerAsync(gym)).ShouldBe(1);
    }

    [Fact]
    public async Task Recording_the_same_scan_twice_counts_once_and_a_refund_happens_once()
    {
        var (gym, location, member, service, memberPlanId) = await PackageAsync(visits: 5);
        var scan = Guid.CreateVersion7();

        await InGymAsync(gym, api => api.RecordUsageAsync(member.GymUserId, service, location, DateTimeOffset.UtcNow, "CheckIn", scan, Ct));
        await InGymAsync(gym, api => api.RecordUsageAsync(member.GymUserId, service, location, DateTimeOffset.UtcNow, "CheckIn", scan, Ct));
        (await LedgerAsync(gym)).ShouldBe(1);

        await InGymAsync(gym, async api => { await api.RefundUsageAsync(memberPlanId, service, "CheckIn", scan, DateTimeOffset.UtcNow, Ct); return true; });
        await InGymAsync(gym, async api => { await api.RefundUsageAsync(memberPlanId, service, "CheckIn", scan, DateTimeOffset.UtcNow, Ct); return true; });
        (await LedgerAsync(gym)).ShouldBe(0, "one use, one refund");
    }

    [Fact]
    public async Task An_unlimited_plan_writes_nothing_to_the_ledger()
    {
        var (gym, location, member, service, _) = await PackageAsync(visits: null);

        var decision = await InGymAsync(gym, api => api.RecordUsageAsync(member.GymUserId, service, location, DateTimeOffset.UtcNow, "CheckIn", Guid.CreateVersion7(), Ct));

        decision.Allowed.ShouldBeTrue();
        (await LedgerAsync(gym)).ShouldBe(0);
    }

    [Fact]
    public async Task Members_see_their_own_plans_with_what_is_left_and_the_desk_sees_anyones()
    {
        var (gym, location, member, service, memberPlanId) = await PackageAsync(visits: 12);
        await InGymAsync(gym, api => api.RecordUsageAsync(member.GymUserId, service, location, DateTimeOffset.UtcNow, "CheckIn", Guid.CreateVersion7(), Ct));
        var desk = await TestData.AddPersonAsync(Admin, gym, roles: ["FrontDesk"]);
        var stranger = await TestData.AddPersonAsync(Admin, gym, roles: ["Member"]);

        var mine = await fixture.Api.ClientFor(member.UserId).GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/me/plans", Ct);
        var plan = mine.EnumerateArray().Single();
        plan.GetProperty("status").GetString().ShouldBe("Active");
        plan.GetProperty("price").GetProperty("amount").GetInt64().ShouldBe(900000);
        var allowance = plan.GetProperty("allowances").EnumerateArray().Single();
        allowance.GetProperty("used").GetInt32().ShouldBe(1);
        allowance.GetProperty("remaining").GetInt32().ShouldBe(11);

        (await fixture.Api.ClientFor(desk.UserId).GetAsync(new Uri($"/api/v1/gyms/{gym}/member-plans/{memberPlanId}", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await fixture.Api.ClientFor(stranger.UserId).GetAsync(new Uri($"/api/v1/gyms/{gym}/member-plans/{memberPlanId}", UriKind.Relative), Ct))
            .ShouldBeProblem(HttpStatusCode.NotFound, "billing.member_plan_not_found");
    }

    /// <summary>A gym with a location, an offer of <paramref name="visits"/> visits in total (null = unlimited), and a member who bought it.</summary>
    private async Task<(Guid Gym, Guid Location, TestData.Member Member, Guid Service, Guid MemberPlanId)> PackageAsync(int? visits)
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var location = Guid.CreateVersion7();
        await TestData.ExecuteAsync(Admin,
            "INSERT INTO tenancy.locations (id, gym_id, name, time_zone, is_active, created_at, updated_at) VALUES ($1, $2, 'Centar', 'Europe/Skopje', true, now(), now())", location, gym);
        var member = await TestData.AddPersonAsync(Admin, gym, roles: ["Member"]);

        await using var scope = fixture.Api.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gym);
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
        var service = Service.Create(gym, "Personal training", ServiceKind.Appointment, null, true, 60, false);
        var offer = Plan.Create(gym, new PlanDetails(
            "PT", null, new Money(900000, "MKD"), BillingType.OneTime, null, 30, LocationAccess.AllLocations, [], 0, 0, Money.Zero("MKD"),
            [new EntitlementDetails(service.Id, visits is null ? AllowanceType.Unlimited : AllowanceType.Total, visits, null)]));
        var bought = MemberPlan.Start(gym, member.GymUserId, offer, PaymentProviderKind.Manual, DateTimeOffset.UtcNow.AddDays(-1));
        db.AddRange(service, offer, bought);
        await db.SaveChangesAsync(Ct);
        return (gym, location, member, service.Id, bought.Id);
    }

    /// <summary>Runs Billing's public API like another module would: in its own scope, with the gym selected.</summary>
    private async Task<T> InGymAsync<T>(Guid gym, Func<IBillingApi, Task<T>> action)
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gym);
        return await action(scope.ServiceProvider.GetRequiredService<IBillingApi>());
    }

    /// <summary>Uses minus refunds in the gym's ledger.</summary>
    private async Task<int> LedgerAsync(Guid gym)
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gym);
        return -await scope.ServiceProvider.GetRequiredService<BillingDbContext>().Usages.SumAsync(u => u.Delta, Ct);
    }
}
