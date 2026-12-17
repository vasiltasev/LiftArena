using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LiftArena.Billing.Domain;
using LiftArena.Billing.Persistence;
using LiftArena.CheckIn.Domain;
using LiftArena.Identity.Contracts;
using LiftArena.SharedKernel.Auditing;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace LiftArena.IntegrationTests;

/// <summary>#41, #43: the door. Codes are made with the API's own master key, like the phone does.</summary>
public sealed class CheckInScanTests(DatabaseFixture fixture)
{
    private readonly CheckInWorld _world = new(fixture);

    private string Admin => fixture.AdminConnectionString;

    private static long Now => CheckInWorld.Now;

    private Task<CheckInWorld.Desk> DeskAsync() => _world.DeskAsync(Ct);

    private Task SellAsync(CheckInWorld.Desk desk, Guid planId) => _world.SellAsync(desk, planId, Ct);

    private Task CredentialAsync(CheckInWorld.Desk desk) => _world.CredentialAsync(desk, Ct);

    private string Code(CheckInWorld.Desk desk, long window, int version = 1) => _world.Code(desk, window, version);

    private HttpClient Client(Guid userId) => _world.Client(userId);

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_member_with_a_plan_gets_in_once_per_code_and_again_the_same_day_without_a_second_visit()
    {
        var desk = await DeskAsync();
        await SellAsync(desk, desk.Monthly);
        await CredentialAsync(desk);

        var first = await ScanAsync(desk, Code(desk, window: Now));
        first.GetProperty("result").GetString().ShouldBe("Allowed");
        first.GetProperty("isReentry").GetBoolean().ShouldBeFalse();
        first.GetProperty("method").GetString().ShouldBe("QrFrontDesk");
        first.GetProperty("person").GetProperty("firstName").GetString().ShouldBe("Ana");

        (await ScanAsync(desk, Code(desk, window: Now))).GetProperty("denialReason").GetString().ShouldBe("AlreadyUsed"); // screenshot replay

        var again = await ScanAsync(desk, Code(desk, window: Now + 1)); // popped out and back
        again.GetProperty("result").GetString().ShouldBe("Allowed");
        again.GetProperty("isReentry").GetBoolean().ShouldBeTrue();

        var occupancy = await Client(desk.DeskUserId).GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{desk.Gym}/locations/{desk.Location}/occupancy", Ct);
        occupancy.GetProperty("peopleIn").GetInt32().ShouldBe(1, "one person, two entries");
        occupancy.GetProperty("windowMinutes").GetInt32().ShouldBe(120);

        // #170: members read the gym-wide occupancy (shown by default), per open location.
        var forMembers = await Client(desk.MemberUserId).GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{desk.Gym}/occupancy", Ct);
        forMembers.GetProperty("shown").GetBoolean().ShouldBeTrue();
        forMembers.GetProperty("locations")[0].GetProperty("peopleIn").GetInt32().ShouldBe(1);

        var feed = await Client(desk.DeskUserId).GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{desk.Gym}/checkins?locationId={desk.Location}&limit=2", Ct);
        feed.GetProperty("items").GetArrayLength().ShouldBe(2);
        feed.GetProperty("items")[0].GetProperty("isReentry").GetBoolean().ShouldBeTrue("newest first");
        var next = feed.GetProperty("nextCursor").GetGuid();
        var older = await Client(desk.DeskUserId).GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{desk.Gym}/checkins?locationId={desk.Location}&limit=2&cursor={next}", Ct);
        older.GetProperty("items").GetArrayLength().ShouldBe(1);
        older.GetProperty("items")[0].GetProperty("person").GetProperty("lastName").GetString().ShouldBe("Petrovska");
    }

    [Fact]
    public async Task Each_reason_to_stay_out_is_named_and_unknown_codes_reveal_nobody()
    {
        var desk = await DeskAsync();
        await CredentialAsync(desk);

        (await ScanAsync(desk, Code(desk, window: Now))).GetProperty("denialReason").GetString().ShouldBe("NoActiveMembership");
        (await ScanAsync(desk, Code(desk, window: Now - 2))).GetProperty("denialReason").GetString().ShouldBe("ExpiredCode");

        var forged = await ScanAsync(desk, Code(desk, window: Now + 1)[..^4] + "AAAA");
        forged.GetProperty("denialReason").GetString().ShouldBe("InvalidCode");
        forged.GetProperty("person").ValueKind.ShouldBe(JsonValueKind.Null);
        (await ScanAsync(desk, "https://example.com/not-a-code")).GetProperty("denialReason").GetString().ShouldBe("InvalidCode");

        // A valid code of another gym's member: the same as garbage here.
        var other = await DeskAsync();
        await CredentialAsync(other);
        var stranger = await ScanAsync(desk, Code(other, window: Now));
        stranger.GetProperty("denialReason").GetString().ShouldBe("InvalidCode");
        stranger.GetProperty("person").ValueKind.ShouldBe(JsonValueKind.Null);

        // Lost phone: after a reset the old codes fail (shown with the person, so the desk notices).
        await Client(desk.MemberUserId).PostAsync(new Uri($"/api/v1/gyms/{desk.Gym}/me/checkin-credential/reset", UriKind.Relative), null, Ct);
        var old = await ScanAsync(desk, Code(desk, window: Now + 1, version: 1));
        old.GetProperty("denialReason").GetString().ShouldBe("InvalidCode");
        old.GetProperty("person").GetProperty("firstName").GetString().ShouldBe("Ana");

        await TestData.ExecuteAsync(Admin, "UPDATE tenancy.gym_users SET status = 'Suspended' WHERE id = $1", desk.MemberGymUserId);
        (await ScanAsync(desk, Code(desk, window: Now + 1, version: 2))).GetProperty("denialReason").GetString().ShouldBe("AccountSuspended");

        // Every attempt is kept.
        var denied = await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM checkin.check_ins WHERE gym_id = $1 AND result = 'Denied'", desk.Gym);
        denied.ShouldBe(7);
    }

    [Fact]
    public async Task A_published_waiver_must_be_signed_first()
    {
        var desk = await DeskAsync();
        await SellAsync(desk, desk.Monthly);
        await CredentialAsync(desk);
        var owner = await TestData.AddPersonAsync(Admin, desk.Gym, roles: ["Owner"]);
        var ownerClient = Client(owner.UserId);
        await ownerClient.PutAsJsonAsync($"/api/v1/gyms/{desk.Gym}/waiver/draft", new { title = "Rules", body = "Train safely.", requiresResign = false }, Ct);
        var published = await ownerClient.PostAsync(new Uri($"/api/v1/gyms/{desk.Gym}/waiver/draft/publish", UriKind.Relative), null, Ct);
        var templateId = (await published.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        (await ScanAsync(desk, Code(desk, window: Now))).GetProperty("denialReason").GetString().ShouldBe("WaiverNotSigned");

        (await Client(desk.MemberUserId).PostAsJsonAsync($"/api/v1/gyms/{desk.Gym}/waiver/sign", new { templateId, signedName = "Ana Petrovska" }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.Created);
        (await ScanAsync(desk, Code(desk, window: Now + 1))).GetProperty("result").GetString().ShouldBe("Allowed");
    }

    [Fact]
    public async Task Staff_scan_only_at_their_own_locations()
    {
        var desk = await DeskAsync();
        await CredentialAsync(desk);
        var elsewhere = Guid.CreateVersion7();
        await TestData.ExecuteAsync(Admin,
            "INSERT INTO tenancy.locations (id, gym_id, name, time_zone, is_active, created_at, updated_at) VALUES ($1, $2, 'Aerodrom', 'Europe/Skopje', true, now(), now())", elsewhere, desk.Gym);

        (await Client(desk.DeskUserId).PostAsJsonAsync($"/api/v1/gyms/{desk.Gym}/checkins/scan", new { code = Code(desk, window: Now), locationId = elsewhere }, Ct))
            .ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");
        (await Client(desk.DeskUserId).PostAsJsonAsync($"/api/v1/gyms/{desk.Gym}/checkins/scan", new { code = Code(desk, window: Now), locationId = Guid.CreateVersion7() }, Ct))
            .ShouldBeProblem(HttpStatusCode.NotFound, "tenancy.location_not_found");
        (await Client(desk.MemberUserId).PostAsJsonAsync($"/api/v1/gyms/{desk.Gym}/checkins/scan", new { code = Code(desk, window: Now), locationId = desk.Location }, Ct))
            .ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");
    }

    [Fact]
    public async Task The_desk_sees_the_status_and_checks_in_by_name_and_a_day_pass_covers_the_whole_day()
    {
        var desk = await DeskAsync();
        var statusUrl = $"/api/v1/gyms/{desk.Gym}/members/{desk.MemberGymUserId}/checkin-status?locationId={desk.Location}";
        var before = await Client(desk.DeskUserId).GetFromJsonAsync<JsonElement>(statusUrl, Ct);
        before.GetProperty("canEnter").GetBoolean().ShouldBeFalse();
        before.GetProperty("denialReason").GetString().ShouldBe("NoActiveMembership");

        await SellAsync(desk, desk.DayPass);
        (await Client(desk.DeskUserId).GetFromJsonAsync<JsonElement>(statusUrl, Ct)).GetProperty("canEnter").GetBoolean().ShouldBeTrue();

        var manual = await ManualAsync(desk);
        manual.GetProperty("result").GetString().ShouldBe("Allowed");
        manual.GetProperty("method").GetString().ShouldBe("Manual");
        var scannedBy = await TestData.ScalarAsync<Guid>(Admin, "SELECT scanned_by_gym_user_id FROM checkin.check_ins WHERE id = $1", manual.GetProperty("id").GetGuid());
        scannedBy.ShouldBe(desk.DeskGymUserId);

        (await ManualAsync(desk)).GetProperty("isReentry").GetBoolean().ShouldBeTrue();
        var manualEntries = await AuditTrail.OfAsync(Admin, desk.Gym, AuditActions.ManualCheckIn);
        manualEntries.Count.ShouldBe(2, "both manual check-ins are audited");
        manualEntries.ShouldAllBe(e => e.ActorGymUserId == desk.DeskGymUserId && e.SubjectGymUserId == desk.MemberGymUserId && e.LocationId == desk.Location);

        (await Client(desk.DeskUserId).PostAsJsonAsync($"/api/v1/gyms/{desk.Gym}/checkins/manual", new { gymUserId = Guid.CreateVersion7(), locationId = desk.Location }, Ct))
            .ShouldBeProblem(HttpStatusCode.NotFound, "tenancy.member_not_found");
    }

    [Fact]
    public async Task Two_scans_of_one_code_at_the_same_moment_let_one_person_in()
    {
        var desk = await DeskAsync();
        await SellAsync(desk, desk.Monthly);
        await CredentialAsync(desk);
        var code = Code(desk, window: Now);

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => ScanAsync(desk, code)));
        results.Count(r => r.GetProperty("result").GetString() == "Allowed").ShouldBe(1);
        results.Count(r => r.GetProperty("denialReason").GetString() == "AlreadyUsed").ShouldBe(3);
    }

    private async Task<JsonElement> ScanAsync(CheckInWorld.Desk desk, string code)
    {
        var response = await Client(desk.DeskUserId).PostAsJsonAsync($"/api/v1/gyms/{desk.Gym}/checkins/scan", new { code, locationId = desk.Location }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private async Task<JsonElement> ManualAsync(CheckInWorld.Desk desk)
    {
        var response = await Client(desk.DeskUserId).PostAsJsonAsync($"/api/v1/gyms/{desk.Gym}/checkins/manual", new { gymUserId = desk.MemberGymUserId, locationId = desk.Location }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }
}
