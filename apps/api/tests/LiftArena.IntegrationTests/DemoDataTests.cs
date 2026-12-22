using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LiftArena.Host.Demo;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace LiftArena.IntegrationTests;

/// <summary>
/// #206: "--mode demo" writes two gyms with three months of history that the real app reads correctly, keeps every
/// derived count consistent, and gives the same result when run again (the nightly reset).
/// Runs with the outbox / worker tests, not beside them: a worker run executes due recurring jobs (attendance,
/// finishing workouts, analytics), which would change the demo data between the two seeds this test compares.
/// </summary>
[Collection(OutboxCollection.Name)]
public class DemoDataTests(DatabaseFixture fixture)
{
    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Demo_data_is_consistent_readable_by_the_app_and_the_same_after_a_reset()
    {
        // Like --mode demo: the migrations role writes the rows; the modules' contracts (accounts, analytics) run in the
        // test API. Not a second host: hosts starting in parallel race on Serilog's bootstrap logger (see DatabaseFixture).
        await using (var owner = NpgsqlDataSource.Create(Admin))
        {
            var seeder = new DemoSeeder(owner, fixture.Api.Services.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System, NullLogger<DemoSeeder>.Instance);
            (await seeder.RunAsync(Ct)).ShouldBe(0);
            var first = await CountsAsync();
            (await seeder.RunAsync(Ct)).ShouldBe(0); // the nightly reset
            (await CountsAsync()).ShouldBe(first, "a second run replaces the demo, it doesn't add to it");
        }

        var gym = DemoSeeder.IronPeakId;
        (await Scalar("SELECT count(*) FROM tenancy.gym_user_roles WHERE gym_id = $1 AND role = 'Member'", gym)).ShouldBeGreaterThanOrEqualTo(30);
        (await Scalar("SELECT count(*) FROM billing.payment_refunds WHERE gym_id = $1", gym)).ShouldBe(1);
        (await Scalar("SELECT count(*) FROM billing.gym_payment_accounts WHERE gym_id = $1 AND charges_enabled", gym)).ShouldBe(1, "Demo:StripeAccounts:IronPeak (Development settings) survives the reset");
        (await Scalar("SELECT count(*) FROM billing.gym_payment_accounts WHERE gym_id = $1", DemoSeeder.ZenFlowId)).ShouldBe(0, "no account configured: cash only");
        (await Scalar("SELECT count(DISTINCT status) FROM billing.member_plans WHERE gym_id = $1", gym)).ShouldBeGreaterThanOrEqualTo(4, "active, past due, cancelled, expired");

        // Derived counts agree with the rows they summarize.
        (await Scalar("""
            SELECT count(*) FROM scheduling.class_sessions s
            WHERE s.gym_id = ANY($1) AND s.booked_count <> (SELECT count(*) FROM scheduling.class_bookings b WHERE b.class_session_id = s.id AND b.status NOT IN ('Cancelled', 'LateCancelled'))
            """, new[] { DemoSeeder.IronPeakId, DemoSeeder.ZenFlowId })).ShouldBe(0, "booked places = bookings");
        (await Scalar("SELECT count(*) FROM scheduling.class_sessions WHERE gym_id = $1 AND booked_count > capacity", gym)).ShouldBe(0);
        (await Scalar("SELECT count(*) FROM (SELECT product_id, location_id FROM sales.stock_movements WHERE gym_id = $1 GROUP BY 1, 2 HAVING sum(delta) < 0) x", gym)).ShouldBe(0, "never below zero stock");
        (await Scalar("""
            SELECT count(*) FROM sales.cash_drawer_sessions d
            WHERE d.gym_id = $1 AND d.closed_at IS NOT NULL
              AND d.expected_cash_amount <> d.opening_cash_amount + (SELECT coalesce(sum(total_amount), 0) FROM sales.sales s WHERE s.cash_drawer_session_id = d.id AND s.method = 'Cash')
            """, gym)).ShouldBe(0, "expected cash = opening + cash sales");
        (await Scalar("""
            SELECT count(*) FROM scheduling.class_bookings b
            WHERE b.gym_id = $1 AND b.member_plan_id IN (SELECT m.id FROM billing.member_plans m JOIN billing.plan_entitlements e ON e.plan_id = m.plan_id JOIN billing.services s ON s.id = e.service_id WHERE s.kind = 'Class' AND e.allowance_type <> 'Unlimited')
              AND NOT EXISTS (SELECT 1 FROM billing.entitlement_usages u WHERE u.reference_id = b.id AND u.reference_type = 'ClassBooking')
            """, gym)).ShouldBe(0, "every limited booking used one class from the plan");

        // The app reads it: the owner logs in with the demo password and sees members, numbers and the front desk.
        var api = fixture.Api.CreateClient();
        var login = await api.PostAsJsonAsync("/api/v1/auth/login", new { Email = "owner@ironpeak.local", Password = DemoSeeder.Password, DeviceName = "test" }, Ct);
        login.StatusCode.ShouldBe(HttpStatusCode.OK);
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("accessToken").GetString();
        api.DefaultRequestHeaders.Authorization = new("Bearer", token);

        var members = await api.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/members?pageSize=50", Ct);
        members.GetProperty("totalCount").GetInt32().ShouldBeGreaterThanOrEqualTo(30);
        var overview = await api.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/analytics/overview", Ct);
        var kpis = overview.GetProperty("kpis");
        kpis.GetProperty("checkIns").GetInt32().ShouldBeGreaterThan(200, "a month of visits");
        kpis.GetProperty("revenue").GetProperty("amount").GetInt64().ShouldBeGreaterThan(0);
        kpis.GetProperty("activeMembers").GetInt32().ShouldBeGreaterThan(20);
        overview.GetProperty("level").GetString().ShouldBe("Full", "Iron Peak is on Pro");
        var heatmap = await api.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/analytics/heatmap", Ct);
        heatmap.ToString().ShouldNotBe("[]");
        var locations = await api.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/locations", Ct);
        var centar = locations.EnumerateArray().Single(l => l.GetProperty("name").GetString() == "Центар").GetProperty("id").GetGuid();
        var desk = await api.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/checkins?locationId={centar}", Ct);
        desk.GetProperty("items").GetArrayLength().ShouldBeGreaterThan(0);
        var drawer = await api.GetAsync(new Uri($"/api/v1/gyms/{gym}/cash-drawers/current?locationId={centar}", UriKind.Relative), Ct);
        // The demo opens the day's drawer at 06:55 and closes it at 22:05 (gym time), like a real desk.
        var hour = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Europe/Skopje")).Hour;
        if (hour is >= 7 and < 22)
        {
            drawer.StatusCode.ShouldBe(HttpStatusCode.OK, "today's drawer is open");
        }
        else if (hour < 7)
        {
            drawer.StatusCode.ShouldBe(HttpStatusCode.NoContent, "nobody has opened today's drawer yet");
        }

        // A member sees their plan, history and workouts; Zen Flow (Starter) gets the basic analytics.
        var member = await Scalar<Guid>("SELECT id FROM identity.users WHERE email = 'elena.stojanovska@ironpeak.local'");
        var phone = fixture.Api.ClientFor(member);
        (await phone.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/me/plans", Ct)).GetArrayLength().ShouldBeGreaterThan(0);
        (await phone.GetFromJsonAsync<JsonElement>("/api/v1/me/workouts", Ct)).GetProperty("items").GetArrayLength().ShouldBeGreaterThan(0);
        (await phone.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/me/bookings", Ct)).GetArrayLength().ShouldBeGreaterThan(0);
        var zen = fixture.Api.ClientFor(await Scalar<Guid>("SELECT id FROM identity.users WHERE email = 'owner@zenflow.local'"));
        (await zen.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{DemoSeeder.ZenFlowId}/analytics/overview", Ct)).GetProperty("level").GetString().ShouldBe("Basic");
    }

    private async Task<string> CountsAsync()
    {
        string[] tables =
        [
            "tenancy.gym_users", "billing.member_plans", "billing.payments", "scheduling.class_sessions", "scheduling.class_bookings",
            "scheduling.appointments", "checkin.check_ins", "sales.sales", "messaging.messages", "analytics.daily_gym_stats",
        ];
        var counts = new List<string>();
        foreach (var table in tables)
        {
            counts.Add($"{table}={await Scalar($"SELECT count(*) FROM {table} WHERE gym_id = ANY($1)", new[] { DemoSeeder.IronPeakId, DemoSeeder.ZenFlowId })}");
        }

        counts.Add($"workouts={await Scalar("SELECT count(*) FROM training.workouts WHERE tenant_gym_id = ANY($1)", new[] { DemoSeeder.IronPeakId, DemoSeeder.ZenFlowId })}");
        return string.Join(", ", counts);
    }

    private Task<long> Scalar(string sql, params object[] values) => TestData.ScalarAsync<long>(Admin, sql, values);

    private Task<T> Scalar<T>(string sql) => TestData.ScalarAsync<T>(Admin, sql);
}
