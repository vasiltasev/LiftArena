using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace LiftArena.IntegrationTests;

/// <summary>#40: the QR credential: a derived secret per person and gym, reset by the member or the desk.</summary>
public sealed class CheckInCredentialTests(DatabaseFixture fixture)
{
    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_secret_is_stable_per_version_and_a_reset_replaces_it()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var member = await TestData.AddPersonAsync(Admin, gym, roles: ["Member"]);
        var client = Client(member.UserId);

        var first = await GetAsync(client, gym);
        first.GetProperty("gymUserId").GetGuid().ShouldBe(member.GymUserId);
        first.GetProperty("version").GetInt32().ShouldBe(1);
        first.GetProperty("windowSeconds").GetInt32().ShouldBe(30);
        first.GetProperty("purpose").GetString().ShouldBe("E");
        (await GetAsync(client, gym)).GetProperty("secret").GetString().ShouldBe(first.GetProperty("secret").GetString(), "the same until a reset");

        var reset = await client.PostAsync(new Uri($"/api/v1/gyms/{gym}/me/checkin-credential/reset", UriKind.Relative), null, Ct);
        var after = await reset.Content.ReadFromJsonAsync<JsonElement>(Ct);
        after.GetProperty("version").GetInt32().ShouldBe(2);
        after.GetProperty("secret").GetString().ShouldNotBe(first.GetProperty("secret").GetString());

        // Nothing secret is stored: only the version and the replay marker.
        var stored = await TestData.ScalarAsync<int>(Admin, "SELECT credential_version FROM checkin.checkin_credentials WHERE gym_user_id = $1", member.GymUserId);
        stored.ShouldBe(2);
    }

    [Fact]
    public async Task Each_gym_gets_its_own_secret()
    {
        var gymA = await TestData.CreateGymAsync(Admin);
        var gymB = await TestData.CreateGymAsync(Admin);
        var inA = await TestData.AddPersonAsync(Admin, gymA, roles: ["Member"]);
        var userId = inA.UserId;
        await TestData.AddUserToGymAsync(Admin, gymB, userId, "Active", null, "Member");

        var a = await GetAsync(Client(userId), gymA);
        var b = await GetAsync(Client(userId), gymB);
        a.GetProperty("secret").GetString().ShouldNotBe(b.GetProperty("secret").GetString());
    }

    [Fact]
    public async Task The_desk_resets_a_members_code_but_a_member_cant_reset_someone_elses()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var desk = await TestData.AddPersonAsync(Admin, gym, roles: ["FrontDesk"]);
        var member = await TestData.AddPersonAsync(Admin, gym, roles: ["Member"]);
        var other = await TestData.AddPersonAsync(Admin, gym, roles: ["Member"]);
        var before = await GetAsync(Client(member.UserId), gym);

        var url = new Uri($"/api/v1/gyms/{gym}/members/{member.GymUserId}/checkin-credential/reset", UriKind.Relative);
        (await Client(other.UserId).PostAsync(url, null, Ct)).ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");
        (await Client(desk.UserId).PostAsync(url, null, Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await GetAsync(Client(member.UserId), gym)).GetProperty("version").GetInt32().ShouldBe(before.GetProperty("version").GetInt32() + 1);

        var otherGym = await TestData.CreateGymAsync(Admin);
        var stranger = await TestData.AddPersonAsync(Admin, otherGym, roles: ["Member"]);
        (await Client(desk.UserId).PostAsync(new Uri($"/api/v1/gyms/{gym}/members/{stranger.GymUserId}/checkin-credential/reset", UriKind.Relative), null, Ct))
            .ShouldBeProblem(HttpStatusCode.NotFound, "tenancy.member_not_found");
    }

    private async Task<JsonElement> GetAsync(HttpClient client, Guid gym) =>
        await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/me/checkin-credential", Ct);

    private HttpClient Client(Guid userId)
    {
        var client = fixture.Api.CreateClient();
        client.DefaultRequestHeaders.Add(TestLogin.Header, userId.ToString());
        return client;
    }
}
