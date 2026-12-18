using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace LiftArena.IntegrationTests;

/// <summary>#189: the read model matches a known day, the plan's tier limits what's shown, other gyms never count.</summary>
public class AnalyticsTests(DatabaseFixture fixture)
{
    private readonly CheckInWorld _world = new(fixture);

    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_known_day_comes_out_of_the_read_model_with_kpis_heatmap_and_breakdowns()
    {
        var (desk, owner) = await GymAsync();
        await _world.SellAsync(desk, desk.Monthly, Ct); // 100 MKD cash, a monthly plan
        (await _world.Client(desk.DeskUserId).PostAsJsonAsync($"/api/v1/gyms/{desk.Gym}/checkins/manual", new { gymUserId = desk.MemberGymUserId, locationId = desk.Location }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        // Another gym's busy day must not leak in.
        var other = await _world.DeskAsync(Ct);
        await _world.SellAsync(other, other.Monthly, Ct);

        (await owner.PostAsync(new Uri($"/api/v1/gyms/{desk.Gym}/analytics/rebuild?days=2", UriKind.Relative), null, Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await owner.PostAsync(new Uri($"/api/v1/gyms/{desk.Gym}/analytics/rebuild?days=2", UriKind.Relative), null, Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM analytics.daily_gym_stats WHERE gym_id = $1 AND location_id IS NULL", desk.Gym))
            .ShouldBe(2, "rebuilding again replaces the rows");

        var overview = await owner.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{desk.Gym}/analytics/overview", Ct);
        overview.GetProperty("level").GetString().ShouldBe("Full", "no paid plan yet: Business limits");
        var kpis = overview.GetProperty("kpis");
        kpis.GetProperty("activeMembers").GetInt32().ShouldBe(1);
        kpis.GetProperty("newMembers").GetInt32().ShouldBe(1);
        kpis.GetProperty("mrr").GetProperty("amount").GetInt64().ShouldBe(100_00);
        kpis.GetProperty("revenue").GetProperty("amount").GetInt64().ShouldBe(100_00);
        kpis.GetProperty("checkIns").GetInt32().ShouldBe(1);

        var heatmap = await owner.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{desk.Gym}/analytics/heatmap", Ct);
        heatmap.EnumerateArray().Sum(c => c.GetProperty("checkIns").GetInt32()).ShouldBe(1);
        var methods = await owner.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{desk.Gym}/analytics/breakdown?kind=Method", Ct);
        methods.EnumerateArray().Select(r => $"{r.GetProperty("label").GetString()} {r.GetProperty("value").GetInt64()}").ShouldBe(["Cash 10000"]);
        (await owner.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{desk.Gym}/analytics/breakdown?kind=Offer", Ct))[0].GetProperty("label").GetString().ShouldBe("Monthly");

        var csv = await owner.GetAsync(new Uri($"/api/v1/gyms/{desk.Gym}/analytics/overview?format=csv", UriKind.Relative), Ct);
        csv.Content.Headers.ContentType!.MediaType.ShouldBe("text/csv");
        (await csv.Content.ReadAsStringAsync(Ct)).ShouldContain(",100,100,0,1"); // active 1, MRR 100, revenue 100, products 0, check-ins 1

        (await _world.Client(desk.DeskUserId).GetAsync(new Uri($"/api/v1/gyms/{desk.Gym}/analytics/overview", UriKind.Relative), Ct))
            .ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");
    }

    [Fact]
    public async Task The_starter_plan_gets_kpi_cards_for_the_last_30_days_only()
    {
        var (desk, owner) = await GymAsync();
        var admin = fixture.Api.ClientFor(Guid.CreateVersion7());
        admin.DefaultRequestHeaders.Add(TestLogin.PlatformAdminHeader, "true");
        var paidUntil = DateTime.UtcNow.AddDays(30).ToString("yyyy-MM-dd");
        (await admin.PostAsJsonAsync($"/api/v1/admin/gyms/{desk.Gym}/manual-payment", new { planCode = "starter", interval = "Month", paidUntil }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var overview = await owner.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{desk.Gym}/analytics/overview?from=2026-01-01", Ct);
        overview.GetProperty("level").GetString().ShouldBe("Basic");
        (DateOnly.Parse(overview.GetProperty("to").GetString()!, System.Globalization.CultureInfo.InvariantCulture).DayNumber
            - DateOnly.Parse(overview.GetProperty("from").GetString()!, System.Globalization.CultureInfo.InvariantCulture).DayNumber).ShouldBe(29);
        (await owner.GetAsync(new Uri($"/api/v1/gyms/{desk.Gym}/analytics/heatmap", UriKind.Relative), Ct)).ShouldBeProblem(HttpStatusCode.Forbidden, "analytics.full_tier_required");
        (await owner.GetAsync(new Uri($"/api/v1/gyms/{desk.Gym}/analytics/overview?format=csv", UriKind.Relative), Ct)).ShouldBeProblem(HttpStatusCode.Forbidden, "analytics.full_tier_required");
    }

    private async Task<(CheckInWorld.Desk Desk, HttpClient Owner)> GymAsync()
    {
        var desk = await _world.DeskAsync(Ct);
        await TestData.ExecuteAsync(Admin, "UPDATE tenancy.gyms SET default_time_zone = 'Europe/Skopje' WHERE id = $1", desk.Gym);
        var owner = await TestData.AddPersonAsync(Admin, desk.Gym, roles: ["Owner"]);
        return (desk, fixture.Api.ClientFor(owner.UserId));
    }
}
