using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace LiftArena.IntegrationTests;

/// <summary>#42: registering, pairing, scanning at a kiosk without a login, and revoking.</summary>
public sealed class KioskTests(DatabaseFixture fixture)
{
    private readonly CheckInWorld _world = new(fixture);

    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_paired_kiosk_scans_members_in_on_its_own_until_it_is_revoked()
    {
        var desk = await _world.DeskAsync(Ct);
        await _world.SellAsync(desk, desk.Monthly, Ct);
        await _world.CredentialAsync(desk, Ct);
        var owner = await OwnerAsync(desk);

        var registered = await owner.PostAsJsonAsync($"/api/v1/gyms/{desk.Gym}/devices", new { name = "Centar entrance", locationId = desk.Location }, Ct);
        registered.StatusCode.ShouldBe(HttpStatusCode.Created);
        var body = await registered.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var code = body.GetProperty("pairing").GetProperty("code").GetString()!;
        code.Length.ShouldBe(6);
        body.GetProperty("kiosk").GetProperty("isPaired").GetBoolean().ShouldBeFalse();

        var paired = await Anonymous().PostAsJsonAsync("/api/v1/kiosk/pair", new { code }, Ct);
        var pairBody = await paired.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var token = pairBody.GetProperty("token").GetString()!;
        pairBody.GetProperty("kiosk").GetProperty("deviceName").GetString().ShouldBe("Centar entrance");
        (await Anonymous().PostAsJsonAsync("/api/v1/kiosk/pair", new { code }, Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "checkin.pairing_code_invalid"); // used once

        var kiosk = Kiosk(token);
        (await kiosk.GetFromJsonAsync<JsonElement>("/api/v1/kiosk/me", Ct)).GetProperty("gymId").GetGuid().ShouldBe(desk.Gym);
        var scan = await (await kiosk.PostAsJsonAsync("/api/v1/kiosk/scan", new { code = _world.Code(desk, CheckInWorld.Now) }, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        scan.GetProperty("result").GetString().ShouldBe("Allowed");
        scan.GetProperty("method").GetString().ShouldBe("QrKiosk");
        scan.GetProperty("locationId").GetGuid().ShouldBe(desk.Location);
        var deviceId = await TestData.ScalarAsync<Guid>(Admin, "SELECT device_id FROM checkin.check_ins WHERE id = $1", scan.GetProperty("id").GetGuid());
        deviceId.ShouldBe(body.GetProperty("kiosk").GetProperty("id").GetGuid());

        // The token's secret is never stored, only its hash.
        var stored = await TestData.ScalarAsync<string>(Admin, "SELECT token_hash FROM checkin.checkin_devices WHERE id = $1", deviceId);
        token.ShouldNotContain(stored);
        stored.Length.ShouldBe(64);

        (await owner.DeleteAsync(new Uri($"/api/v1/gyms/{desk.Gym}/devices/{deviceId}", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await kiosk.PostAsJsonAsync("/api/v1/kiosk/scan", new { code = _world.Code(desk, CheckInWorld.Now + 1) }, Ct)).ShouldBeProblem(HttpStatusCode.Unauthorized, "checkin.kiosk_unauthorized");
        (await kiosk.GetAsync(new Uri("/api/v1/kiosk/me", UriKind.Relative), Ct)).ShouldBeProblem(HttpStatusCode.Unauthorized, "checkin.kiosk_unauthorized");
    }

    [Fact]
    public async Task Forged_tokens_and_old_codes_get_nowhere()
    {
        var desk = await _world.DeskAsync(Ct);
        var owner = await OwnerAsync(desk);
        var body = await (await owner.PostAsJsonAsync($"/api/v1/gyms/{desk.Gym}/devices", new { name = "Pool", locationId = desk.Location }, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        var deviceId = body.GetProperty("kiosk").GetProperty("id").GetGuid();
        var code = body.GetProperty("pairing").GetProperty("code").GetString()!;

        // A new code replaces the old one.
        var second = (await (await owner.PostAsync(new Uri($"/api/v1/gyms/{desk.Gym}/devices/{deviceId}/pairing-code", UriKind.Relative), null, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString()!;
        if (second != code)
        {
            (await Anonymous().PostAsJsonAsync("/api/v1/kiosk/pair", new { code }, Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "checkin.pairing_code_invalid");
        }

        // An expired code.
        await TestData.ExecuteAsync(Admin, "UPDATE checkin.kiosk_pairing_codes SET expires_at = now() - interval '1 minute' WHERE device_id = $1", deviceId);
        (await Anonymous().PostAsJsonAsync("/api/v1/kiosk/pair", new { code = second }, Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "checkin.pairing_code_invalid");

        var fresh = (await (await owner.PostAsync(new Uri($"/api/v1/gyms/{desk.Gym}/devices/{deviceId}/pairing-code", UriKind.Relative), null, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString()!;
        var token = (await (await Anonymous().PostAsJsonAsync("/api/v1/kiosk/pair", new { code = fresh }, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("token").GetString()!;
        var parts = token.Split('.');

        (await Kiosk($"{parts[0]}.{parts[1]}.{new string('A', 43)}").GetAsync(new Uri("/api/v1/kiosk/me", UriKind.Relative), Ct))
            .ShouldBeProblem(HttpStatusCode.Unauthorized, "checkin.kiosk_unauthorized"); // wrong secret
        var otherGym = await TestData.CreateGymAsync(Admin);
        (await Kiosk($"{otherGym:N}.{parts[1]}.{parts[2]}").GetAsync(new Uri("/api/v1/kiosk/me", UriKind.Relative), Ct))
            .ShouldBeProblem(HttpStatusCode.Unauthorized, "checkin.kiosk_unauthorized"); // right secret, other gym: RLS hides the device
        (await Anonymous().PostAsJsonAsync("/api/v1/kiosk/scan", new { code = "x" }, Ct)).ShouldBeProblem(HttpStatusCode.Unauthorized, "checkin.kiosk_unauthorized");
    }

    [Fact]
    public async Task Owners_and_managers_manage_kiosks_at_their_locations_and_the_desk_cant()
    {
        var desk = await _world.DeskAsync(Ct);
        var elsewhere = Guid.CreateVersion7();
        await TestData.ExecuteAsync(Admin,
            "INSERT INTO tenancy.locations (id, gym_id, name, time_zone, is_active, created_at, updated_at) VALUES ($1, $2, 'Aerodrom', 'Europe/Skopje', true, now(), now())", elsewhere, desk.Gym);
        var manager = await TestData.AddPersonAsync(Admin, desk.Gym, roles: ["Manager"]);
        await TestData.AssignLocationAsync(Admin, desk.Gym, manager.GymUserId, desk.Location);
        var managerClient = _world.Client(manager.UserId);
        var owner = await OwnerAsync(desk);
        await owner.PostAsJsonAsync($"/api/v1/gyms/{desk.Gym}/devices", new { name = "Aerodrom door", locationId = elsewhere }, Ct);

        (await managerClient.PostAsJsonAsync($"/api/v1/gyms/{desk.Gym}/devices", new { name = "Door", locationId = elsewhere }, Ct)).ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");
        (await managerClient.PostAsJsonAsync($"/api/v1/gyms/{desk.Gym}/devices", new { name = "Centar door", locationId = desk.Location }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Created);
        var seen = await managerClient.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{desk.Gym}/devices", Ct);
        seen.EnumerateArray().Select(k => k.GetProperty("name").GetString()).ShouldBe(["Centar door"]); // not Aerodrom's

        (await _world.Client(desk.DeskUserId).PostAsJsonAsync($"/api/v1/gyms/{desk.Gym}/devices", new { name = "Mine", locationId = desk.Location }, Ct))
            .ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");
        (await owner.PostAsJsonAsync($"/api/v1/gyms/{desk.Gym}/devices", new { name = "Sauna", locationId = desk.Location, serviceId = Guid.CreateVersion7() }, Ct))
            .ShouldBeProblem(HttpStatusCode.BadRequest, "checkin.service_invalid");
    }

    private async Task<HttpClient> OwnerAsync(CheckInWorld.Desk desk) => _world.Client((await TestData.AddPersonAsync(Admin, desk.Gym, roles: ["Owner"])).UserId);

    private HttpClient Anonymous() => fixture.Api.CreateClient();

    private HttpClient Kiosk(string token)
    {
        var client = fixture.Api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Kiosk", token);
        return client;
    }
}
