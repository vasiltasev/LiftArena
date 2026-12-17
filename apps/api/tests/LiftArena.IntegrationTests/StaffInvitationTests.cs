using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using LiftArena.Identity.Contracts;
using LiftArena.Notifications.Email.Sending;
using LiftArena.SharedKernel.Auditing;
using LiftArena.SharedKernel.Messaging;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.IntegrationTests;

/// <summary>#26: inviting staff, the email link, accepting with a new or existing account, managing the staff list.</summary>
[Collection(OutboxCollection.Name)]
public sealed partial class StaffInvitationTests(DatabaseFixture fixture) : IAsyncLifetime
{
    private const string Password = "correct horse battery";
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
    public async Task A_new_person_accepts_with_a_new_account_and_works_at_the_invited_location()
    {
        var (gym, owner, location) = await GymWithOwnerAsync();
        var email = NewEmail();

        var invited = await Client(owner).PostAsJsonAsync($"/api/v1/gyms/{gym}/staff/invitations", new { email = email.ToUpperInvariant(), role = "Trainer", locationIds = new[] { location } }, Ct);
        invited.StatusCode.ShouldBe(HttpStatusCode.Created, await invited.Content.ReadAsStringAsync(Ct));
        var token = await TokenFromEmailAsync(email);

        var preview = await Anonymous().PostAsJsonAsync("/api/v1/invitations/preview", new { token }, Ct);
        preview.StatusCode.ShouldBe(HttpStatusCode.OK);
        var details = await preview.Content.ReadFromJsonAsync<JsonElement>(Ct);
        details.GetProperty("role").GetString().ShouldBe("Trainer");
        details.GetProperty("email").GetString().ShouldBe(email, "stored lower-case");
        details.GetProperty("accountExists").GetBoolean().ShouldBeFalse();
        details.GetProperty("locationNames").EnumerateArray().Select(n => n.GetString()).ShouldBe(["Centar"]);

        var accepted = await Anonymous().PostAsJsonAsync("/api/v1/invitations/accept", NewAccountFields(token), Ct);
        accepted.StatusCode.ShouldBe(HttpStatusCode.OK, await accepted.Content.ReadAsStringAsync(Ct));

        // The account is confirmed already (the link proved the inbox): logging in works at once.
        var login = await Anonymous().PostAsJsonAsync("/api/v1/auth/login", new { email, password = Password, deviceName = "test" }, Ct);
        login.StatusCode.ShouldBe(HttpStatusCode.OK);

        var userId = await UserIdAsync(email);
        var access = await Client(userId).GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/me", Ct);
        access.GetProperty("roles").EnumerateArray().Select(r => r.GetString()).ShouldBe(["Trainer"]);
        access.GetProperty("locationIds").EnumerateArray().Select(l => l.GetGuid()).ShouldBe([location]);

        // A link works once.
        (await Anonymous().PostAsJsonAsync("/api/v1/invitations/accept", NewAccountFields(token), Ct))
            .ShouldBeProblem(HttpStatusCode.Conflict, "tenancy.invitation_used");
    }

    [Fact]
    public async Task A_member_with_an_account_signs_in_and_gets_the_staff_role_next_to_the_member_role()
    {
        var (gym, owner, location) = await GymWithOwnerAsync();
        var email = NewEmail();
        var userId = await RegisterConfirmedAsync(email);
        await TestData.AddUserToGymAsync(Admin, gym, userId, "Active", null, "Member");

        await Client(owner).PostAsJsonAsync($"/api/v1/gyms/{gym}/staff/invitations", new { email, role = "FrontDesk", locationIds = new[] { location } }, Ct);
        var token = await TokenFromEmailAsync(email);
        var preview = await (await Anonymous().PostAsJsonAsync("/api/v1/invitations/preview", new { token }, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        preview.GetProperty("accountExists").GetBoolean().ShouldBeTrue();

        // Choosing "create account" for an address that has one: sign in instead.
        (await Anonymous().PostAsJsonAsync("/api/v1/invitations/accept", NewAccountFields(token), Ct))
            .ShouldBeProblem(HttpStatusCode.Conflict, "tenancy.invitation_account_exists");

        // Someone else signed in can't use it.
        var stranger = await RegisterConfirmedAsync(NewEmail());
        (await Client(stranger).PostAsJsonAsync("/api/v1/invitations/accept", new { token }, Ct))
            .ShouldBeProblem(HttpStatusCode.Forbidden, "tenancy.invitation_other_email");

        var accepted = await Client(userId).PostAsJsonAsync("/api/v1/invitations/accept", new { token }, Ct);
        accepted.StatusCode.ShouldBe(HttpStatusCode.OK, await accepted.Content.ReadAsStringAsync(Ct));
        (await accepted.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("roles").EnumerateArray().Select(r => r.GetString())
            .ShouldBe(["FrontDesk", "Member"], "one presence at the gym, both roles");
    }

    [Fact]
    public async Task Resending_or_cancelling_makes_older_links_stop_working()
    {
        var (gym, owner, location) = await GymWithOwnerAsync();
        var email = NewEmail();
        var created = await Client(owner).PostAsJsonAsync($"/api/v1/gyms/{gym}/staff/invitations", new { email, role = "Trainer", locationIds = new[] { location } }, Ct);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var first = await TokenFromEmailAsync(email);

        (await Client(owner).PostAsync(new Uri($"/api/v1/gyms/{gym}/staff/invitations/{id}/resend", UriKind.Relative), null, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var second = await TokenFromEmailAsync(email);

        second.ShouldNotBe(first);
        (await Anonymous().PostAsJsonAsync("/api/v1/invitations/preview", new { token = first }, Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "tenancy.invitation_invalid");
        (await Anonymous().PostAsJsonAsync("/api/v1/invitations/preview", new { token = second }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await Client(owner).DeleteAsync(new Uri($"/api/v1/gyms/{gym}/staff/invitations/{id}", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await Anonymous().PostAsJsonAsync("/api/v1/invitations/preview", new { token = second }, Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "tenancy.invitation_invalid");
        (await Client(owner).GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/staff/invitations", Ct)).GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task Tampered_or_made_up_tokens_are_refused() =>
        (await Anonymous().PostAsJsonAsync("/api/v1/invitations/preview", new { token = "CfDJ8made-up-token" }, Ct))
            .ShouldBeProblem(HttpStatusCode.NotFound, "tenancy.invitation_invalid");

    [Fact]
    public async Task Inviting_the_same_address_again_replaces_the_open_invitation()
    {
        var (gym, owner, location) = await GymWithOwnerAsync();
        var email = NewEmail();
        await Client(owner).PostAsJsonAsync($"/api/v1/gyms/{gym}/staff/invitations", new { email, role = "Trainer", locationIds = new[] { location } }, Ct);
        await Client(owner).PostAsJsonAsync($"/api/v1/gyms/{gym}/staff/invitations", new { email, role = "Specialist", locationIds = new[] { location } }, Ct);

        var pending = await Client(owner).GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/staff/invitations", Ct);
        pending.GetArrayLength().ShouldBe(1);
        pending[0].GetProperty("role").GetString().ShouldBe("Specialist");
    }

    [Theory]
    [InlineData("Manager", "own", HttpStatusCode.Forbidden)]   // only Owners invite Managers
    [InlineData("Trainer", "other", HttpStatusCode.Forbidden)] // not at a location the Manager doesn't run
    [InlineData("Trainer", "own", HttpStatusCode.Created)]
    public async Task Managers_invite_desk_trainers_and_specialists_to_their_own_locations(string role, string where, HttpStatusCode expected)
    {
        var (gym, _, own) = await GymWithOwnerAsync();
        var other = await LocationAsync(gym, "Aerodrom");
        var manager = await TestData.AddPersonAsync(Admin, gym, roles: ["Manager"]);
        await TestData.AssignLocationAsync(Admin, gym, manager.GymUserId, own);

        var response = await Client(manager.UserId).PostAsJsonAsync(
            $"/api/v1/gyms/{gym}/staff/invitations", new { email = NewEmail(), role, locationIds = new[] { where == "own" ? own : other } }, Ct);

        response.StatusCode.ShouldBe(expected, await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Invitations_need_a_location_unless_they_are_for_an_owner_and_only_this_gyms_locations()
    {
        var (gym, owner, _) = await GymWithOwnerAsync();
        var (_, _, otherGymsLocation) = await GymWithOwnerAsync();

        var noLocation = await Client(owner).PostAsJsonAsync($"/api/v1/gyms/{gym}/staff/invitations", new { email = NewEmail(), role = "Trainer", locationIds = Array.Empty<Guid>() }, Ct);
        noLocation.ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");
        (await noLocation.Content.ReadAsStringAsync(Ct)).ShouldContain("tenancy.locations_required");

        var foreign = await Client(owner).PostAsJsonAsync($"/api/v1/gyms/{gym}/staff/invitations", new { email = NewEmail(), role = "Trainer", locationIds = new[] { otherGymsLocation } }, Ct);
        (await foreign.Content.ReadAsStringAsync(Ct)).ShouldContain("tenancy.location_invalid");

        (await Client(owner).PostAsJsonAsync($"/api/v1/gyms/{gym}/staff/invitations", new { email = NewEmail(), role = "Owner", locationIds = Array.Empty<Guid>() }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task The_owner_changes_roles_and_locations_but_never_removes_the_last_owner()
    {
        var (gym, owner, location) = await GymWithOwnerAsync();
        var second = await LocationAsync(gym, "Karposh");
        var trainer = await StaffAsync(gym, "Trainer", location);
        var client = Client(owner);

        var roles = await client.PutAsJsonAsync($"/api/v1/gyms/{gym}/staff/{trainer.GymUserId}/roles", new { roles = new[] { "Trainer", "FrontDesk" } }, Ct);
        roles.StatusCode.ShouldBe(HttpStatusCode.OK, await roles.Content.ReadAsStringAsync(Ct));
        (await client.PutAsJsonAsync($"/api/v1/gyms/{gym}/staff/{trainer.GymUserId}/locations", new { locationIds = new[] { second } }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var roleEntry = await AuditTrail.SingleAsync(Admin, gym, AuditActions.StaffRolesChanged);
        roleEntry.Before!.Value.GetProperty("roles").EnumerateArray().Select(r => r.GetString()).ShouldBe(["Trainer"]);
        roleEntry.After!.Value.GetProperty("roles").EnumerateArray().Select(r => r.GetString()).ShouldBe(["FrontDesk", "Trainer"]);
        roleEntry.OwnerOnly.ShouldBeTrue();
        (await AuditTrail.SingleAsync(Admin, gym, AuditActions.StaffLocationsChanged)).After!.Value.GetProperty("locations").EnumerateArray()
            .Select(l => l.GetString()).ShouldBe(["Karposh"]);

        // Applies on the trainer's very next request (the access cache is dropped on save).
        var access = await Client(trainer.UserId).GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/me", Ct);
        access.GetProperty("roles").EnumerateArray().Select(r => r.GetString()).ShouldBe(["FrontDesk", "Trainer"]);
        access.GetProperty("locationIds").EnumerateArray().Select(l => l.GetGuid()).ShouldBe([second]);

        var ownerRow = (await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/staff", Ct)).EnumerateArray()
            .Single(s => s.GetProperty("userId").GetGuid() == owner).GetProperty("gymUserId").GetGuid();
        (await client.PutAsJsonAsync($"/api/v1/gyms/{gym}/staff/{ownerRow}/roles", new { roles = new[] { "Manager" } }, Ct))
            .ShouldBeProblem(HttpStatusCode.Conflict, "tenancy.last_owner");
        (await client.DeleteAsync(new Uri($"/api/v1/gyms/{gym}/staff/{ownerRow}", UriKind.Relative), Ct))
            .ShouldBeProblem(HttpStatusCode.Conflict, "tenancy.last_owner");
    }

    [Fact]
    public async Task Removing_staff_keeps_a_member_a_member_and_ends_access_otherwise()
    {
        var (gym, owner, location) = await GymWithOwnerAsync();
        var trainer = await StaffAsync(gym, "Trainer", location);
        var trainingHere = await TestData.AddPersonAsync(Admin, gym, roles: ["Specialist", "Member"]);

        (await Client(owner).DeleteAsync(new Uri($"/api/v1/gyms/{gym}/staff/{trainer.GymUserId}", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await Client(owner).DeleteAsync(new Uri($"/api/v1/gyms/{gym}/staff/{trainingHere.GymUserId}", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await Client(trainer.UserId).GetAsync(new Uri($"/api/v1/gyms/{gym}/me", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound, "left the gym");
        (await Client(trainingHere.UserId).GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/me", Ct))
            .GetProperty("roles").EnumerateArray().Select(r => r.GetString()).ShouldBe(["Member"]);
    }

    [Fact]
    public async Task Managers_remove_only_desk_trainers_and_specialists_from_their_locations()
    {
        var (gym, _, own) = await GymWithOwnerAsync();
        var other = await LocationAsync(gym, "Aerodrom");
        var manager = await StaffAsync(gym, "Manager", own);
        var otherManager = await StaffAsync(gym, "Manager", own);
        var trainerHere = await StaffAsync(gym, "Trainer", own);
        var trainerElsewhere = await StaffAsync(gym, "Trainer", other);
        var client = Client(manager.UserId);

        (await client.DeleteAsync(new Uri($"/api/v1/gyms/{gym}/staff/{otherManager.GymUserId}", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await client.DeleteAsync(new Uri($"/api/v1/gyms/{gym}/staff/{trainerElsewhere.GymUserId}", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await client.DeleteAsync(new Uri($"/api/v1/gyms/{gym}/staff/{manager.GymUserId}", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await client.DeleteAsync(new Uri($"/api/v1/gyms/{gym}/staff/{trainerHere.GymUserId}", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await client.PutAsJsonAsync($"/api/v1/gyms/{gym}/staff/{trainerHere.GymUserId}/roles", new { roles = new[] { "Manager" } }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden, "only the Owner changes roles");
    }

    [Fact]
    public async Task The_checklist_staff_step_is_done_after_an_invitation_or_a_skip()
    {
        var (gym, owner, location) = await GymWithOwnerAsync();
        var (soloGym, soloOwner, _) = await GymWithOwnerAsync();

        await Client(owner).PostAsJsonAsync($"/api/v1/gyms/{gym}/staff/invitations", new { email = NewEmail(), role = "Trainer", locationIds = new[] { location } }, Ct);
        (await Client(soloOwner).PostAsync(new Uri($"/api/v1/gyms/{soloGym}/onboarding/staff/skip", UriKind.Relative), null, Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        foreach (var (g, o) in new[] { (gym, owner), (soloGym, soloOwner) })
        {
            var steps = (await Client(o).GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{g}/onboarding", Ct)).GetProperty("steps").EnumerateArray();
            steps.Single(s => s.GetProperty("key").GetString() == "staff").GetProperty("status").GetString().ShouldBe("Done");
        }
    }

    private async Task<(Guid Gym, Guid OwnerUserId, Guid Location)> GymWithOwnerAsync()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var owner = await RegisterConfirmedAsync(NewEmail());
        await TestData.AddUserToGymAsync(Admin, gym, owner, "Active", null, "Owner");
        return (gym, owner, await LocationAsync(gym, "Centar"));
    }

    private async Task<Guid> LocationAsync(Guid gym, string name)
    {
        var id = Guid.CreateVersion7();
        await TestData.ExecuteAsync(
            Admin,
            "INSERT INTO tenancy.locations (id, gym_id, name, time_zone, is_active, created_at, updated_at) VALUES ($1, $2, $3, 'Europe/Skopje', true, now(), now())",
            id, gym, name);
        return id;
    }

    private async Task<TestData.Member> StaffAsync(Guid gym, string role, Guid location)
    {
        var userId = await RegisterConfirmedAsync(NewEmail());
        var gymUserId = await TestData.AddUserToGymAsync(Admin, gym, userId, "Active", null, role);
        await TestData.AssignLocationAsync(Admin, gym, gymUserId, location);
        return new TestData.Member(gym, userId, gymUserId);
    }

    private async Task<Guid> RegisterConfirmedAsync(string email)
    {
        var identity = _api.Services.CreateScope().ServiceProvider.GetRequiredService<IIdentityApi>();
        var id = await identity.CreateConfirmedAccountAsync(
            new NewAccount(email, Password, "Marko", "Trajkovski", "+38970123456", new DateOnly(1994, 5, 1), "Male", "mk", null, null), Ct);
        return id!.Value;
    }

    private async Task<Guid> UserIdAsync(string email) =>
        (await _api.Services.CreateScope().ServiceProvider.GetRequiredService<IIdentityApi>().FindUserIdByEmailAsync(email, Ct))!.Value;

    /// <summary>Delivers the outbox and returns the token from the newest invitation email to this address.</summary>
    private async Task<string> TokenFromEmailAsync(string email)
    {
        var outbox = _api.Services.GetRequiredService<OutboxProcessor>();
        while (await outbox.ProcessBatchAsync(Ct) > 0)
        {
        }

        var sent = _emails.Sent.Last(e => e.To == email);
        return TokenInLink().Match(sent.Html).Groups[1].Value;
    }

    private static object NewAccountFields(string token) => new
    {
        token, password = Password, firstName = "Marko", lastName = "Trajkovski", phoneNumber = "+38970123456",
        dateOfBirth = "1994-05-01", gender = "Male", preferredLanguage = "mk",
    };

    private HttpClient Client(Guid userId)
    {
        var client = _api.CreateClient();
        client.DefaultRequestHeaders.Add(TestLogin.Header, userId.ToString());
        return client;
    }

    private HttpClient Anonymous() => _api.CreateClient();

    private static string NewEmail() => $"staff-{Guid.NewGuid():N}@example.com";

    [GeneratedRegex("/invitations/accept\\?token=([A-Za-z0-9_-]+)")]
    private static partial Regex TokenInLink();
}
