using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace LiftArena.IntegrationTests;

/// <summary>#128: a trainer's "My members": assigned now, people in the gym first; plans only for one's own members.</summary>
public class MyMembersTests(DatabaseFixture fixture)
{
    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_trainer_sees_their_members_in_the_gym_first_and_only_their_plans()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var location = Guid.CreateVersion7();
        await TestData.ExecuteAsync(Admin,
            "INSERT INTO tenancy.locations (id, gym_id, name, time_zone, is_active, created_at, updated_at) VALUES ($1, $2, 'Centar', 'Europe/Skopje', true, now(), now())", location, gym);
        var owner = fixture.Api.ClientFor((await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"])).UserId);
        var marko = await TestData.AddPersonAsync(Admin, gym, roles: ["Trainer"]);
        var elena = await TestData.AddPersonAsync(Admin, gym, roles: ["Trainer"]);
        var access = await IdAsync(owner, $"/api/v1/gyms/{gym}/services", new { name = "Gym access", kind = "Access" });
        var offer = await IdAsync(owner, $"/api/v1/gyms/{gym}/plans", new
        {
            name = "Monthly", price = new { amount = 180000, currency = "MKD" }, billingType = "Recurring", interval = "Month", locationAccess = "AllLocations",
            minimumCommitmentMonths = 0, maxFreezeDaysPerYear = 0,
            entitlements = new[] { new { serviceId = access, allowanceType = "Unlimited" } },
        });

        async Task<Guid> Member(Guid trainer, string assigned = "now() - interval '1 day'", string? ended = null)
        {
            var person = await TestData.AddPersonAsync(Admin, gym, roles: ["Member"]);
            var sale = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/gyms/{gym}/members/{person.GymUserId}/plans") { Content = JsonContent.Create(new { planId = offer, method = "Cash" }) };
            sale.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            (await owner.SendAsync(sale, Ct)).StatusCode.ShouldBe(HttpStatusCode.Created);
            await TestData.ExecuteAsync(Admin,
                $"""
                INSERT INTO billing.trainer_assignments (id, gym_id, trainer_gym_user_id, member_gym_user_id, type, member_plan_id, starts_at, ends_at, created_at, updated_at)
                SELECT gen_random_uuid(), $1, $2, $3, 'SemiPersonal', id, {assigned}, {ended ?? "NULL"}, now(), now() FROM billing.member_plans WHERE gym_user_id = $3
                """, gym, trainer, person.GymUserId);
            return person.GymUserId;
        }

        var ana = await Member(marko.GymUserId);
        var bojan = await Member(marko.GymUserId);
        var someoneElses = await Member(elena.GymUserId);
        var ended = await Member(marko.GymUserId, ended: "now() - interval '1 hour'");
        await Member(marko.GymUserId, assigned: "now() + interval '20 days'"); // switches to Marko at renewal (#130)

        (await owner.PostAsJsonAsync($"/api/v1/gyms/{gym}/checkins/manual", new { gymUserId = bojan, locationId = location }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        // Ana also trains 1:1 with Marko (#129): one row, both assignments listed, newest first.
        await TestData.ExecuteAsync(Admin,
            "INSERT INTO billing.trainer_assignments (id, gym_id, trainer_gym_user_id, member_gym_user_id, type, starts_at, created_at, updated_at) VALUES (gen_random_uuid(), $1, $2, $3, 'Personal', now() - interval '1 hour', now(), now())",
            gym, marko.GymUserId, ana);

        var trainer = fixture.Api.ClientFor(marko.UserId);
        var mine = await trainer.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/trainers/me/members", Ct);
        mine.EnumerateArray().Select(m => m.GetProperty("gymUserId").GetGuid()).ShouldBe([bojan, ana], "in the gym first; not others', ended or future ones");
        mine[0].GetProperty("inGymSince").ValueKind.ShouldBe(JsonValueKind.String);
        mine[1].GetProperty("inGymSince").ValueKind.ShouldBe(JsonValueKind.Null);
        mine[0].GetProperty("planName").GetString().ShouldBe("Monthly");
        mine[1].GetProperty("assignments").EnumerateArray().Select(x => $"{x.GetProperty("type").GetString()} {x.GetProperty("planName").GetString()}")
            .ShouldBe(["Personal ", "SemiPersonal Monthly"]);
        mine[0].GetProperty("assignments").GetArrayLength().ShouldBe(1);

        var plans = await trainer.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/trainers/me/members/{ana}/plans", Ct);
        plans.GetArrayLength().ShouldBe(1);
        (await trainer.GetAsync(new Uri($"/api/v1/gyms/{gym}/trainers/me/members/{someoneElses}/plans", UriKind.Relative), Ct))
            .ShouldBeProblem(HttpStatusCode.NotFound, "tenancy.member_not_found");
        (await trainer.GetAsync(new Uri($"/api/v1/gyms/{gym}/trainers/me/members/{ended}/plans", UriKind.Relative), Ct))
            .ShouldBeProblem(HttpStatusCode.NotFound, "tenancy.member_not_found");
    }

    private async Task<Guid> IdAsync(HttpClient client, string url, object body)
    {
        var response = await client.PostAsJsonAsync(url, body, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }
}
