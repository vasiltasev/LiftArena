using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LiftArena.Identity.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.IntegrationTests;

/// <summary>#29: the member list (search, status, pages), member detail, notes, suspend / reinstate, permissions.</summary>
public class MemberTests(DatabaseFixture fixture)
{
    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_list_searches_by_name_email_or_phone_filters_by_status_and_pages()
    {
        var (gym, desk) = await GymAsync("FrontDesk");
        var ana = await MemberAsync(gym, "Ana", "Petrovska", "+38970111222");
        var bojan = await MemberAsync(gym, "Bojan", "Angelov", "+38971333444");
        var cveta = await MemberAsync(gym, "Cveta", "Zdravkovska", "+38972555666", status: "Suspended");
        await StaffOnlyAsync(gym); // staff without the member role are not members
        var client = fixture.Api.ClientFor(desk);

        var all = await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/members", Ct);
        all.GetProperty("totalCount").GetInt32().ShouldBe(3);
        all.GetProperty("items").EnumerateArray().Select(m => m.GetProperty("lastName").GetString()).ShouldBe(["Angelov", "Petrovska", "Zdravkovska"]);

        (await Ids(client, gym, "search=petrov")).ShouldBe([ana]);
        (await Ids(client, gym, "search=ana%20petrov")).ShouldBe([ana], "first and last name together");
        (await Ids(client, gym, "search=71333")).ShouldBe([bojan]);
        (await Ids(client, gym, "status=Suspended")).ShouldBe([cveta]);
        (await Ids(client, gym, "search=%25")).ShouldBeEmpty("a typed % is a letter, not a wildcard");

        var paged = await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/members?pageSize=2&page=2", Ct);
        paged.GetProperty("items").EnumerateArray().Select(m => m.GetProperty("gymUserId").GetGuid()).ShouldBe([cveta]);
        paged.GetProperty("totalCount").GetInt32().ShouldBe(3);
    }

    [Fact]
    public async Task The_detail_shows_the_profile_the_desk_needs()
    {
        var (gym, desk) = await GymAsync("FrontDesk");
        var ana = await MemberAsync(gym, "Ana", "Petrovska", "+38970111222");

        var detail = await fixture.Api.ClientFor(desk).GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/members/{ana}", Ct);

        detail.GetProperty("status").GetString().ShouldBe("Active");
        var profile = detail.GetProperty("profile");
        profile.GetProperty("firstName").GetString().ShouldBe("Ana");
        profile.GetProperty("emergencyContactName").GetString().ShouldBe("Marko");
        profile.GetProperty("dateOfBirth").GetString().ShouldBe("1995-04-12");
    }

    [Fact]
    public async Task Managers_keep_notes_and_suspend_members_which_applies_at_once()
    {
        var (gym, manager) = await GymAsync("Manager");
        var (gymUserId, userId) = await MemberWithUserAsync(gym);
        var client = fixture.Api.ClientFor(manager);

        var noted = await client.PatchAsJsonAsync($"/api/v1/gyms/{gym}/members/{gymUserId}", new { notes = "  Knee injury, no squats.  " }, Ct);
        noted.StatusCode.ShouldBe(HttpStatusCode.OK, await noted.Content.ReadAsStringAsync(Ct));
        (await noted.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("notes").GetString().ShouldBe("Knee injury, no squats.");

        (await fixture.Api.ClientFor(userId).GetAsync(new Uri($"/api/v1/gyms/{gym}/me", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.PatchAsJsonAsync($"/api/v1/gyms/{gym}/members/{gymUserId}", new { status = "Suspended" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await fixture.Api.ClientFor(userId).GetAsync(new Uri($"/api/v1/gyms/{gym}/me", UriKind.Relative), Ct))
            .ShouldBeProblem(HttpStatusCode.Forbidden, "tenancy.membership_suspended");

        (await client.PatchAsJsonAsync($"/api/v1/gyms/{gym}/members/{gymUserId}", new { status = "Active" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await fixture.Api.ClientFor(userId).GetAsync(new Uri($"/api/v1/gyms/{gym}/me", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Staff_who_also_train_here_are_handled_on_the_staff_page_not_suspended_here()
    {
        var (gym, owner) = await GymAsync("Owner");
        var trainer = await TestData.AddPersonAsync(Admin, gym, roles: ["Trainer", "Member"]);

        (await fixture.Api.ClientFor(owner).PatchAsJsonAsync($"/api/v1/gyms/{gym}/members/{trainer.GymUserId}", new { status = "Suspended" }, Ct))
            .ShouldBeProblem(HttpStatusCode.Conflict, "tenancy.member_is_staff");
    }

    [Theory]
    [InlineData("FrontDesk", HttpStatusCode.OK, HttpStatusCode.Forbidden)]
    [InlineData("Trainer", HttpStatusCode.Forbidden, HttpStatusCode.Forbidden)]
    [InlineData("Member", HttpStatusCode.Forbidden, HttpStatusCode.Forbidden)]
    public async Task The_desk_reads_and_only_owners_and_managers_edit(string role, HttpStatusCode read, HttpStatusCode write)
    {
        var (gym, person) = await GymAsync(role);
        var ana = await MemberAsync(gym, "Ana", "Petrovska", "+38970111222");
        var client = fixture.Api.ClientFor(person);

        (await client.GetAsync(new Uri($"/api/v1/gyms/{gym}/members", UriKind.Relative), Ct)).StatusCode.ShouldBe(read);
        (await client.PatchAsJsonAsync($"/api/v1/gyms/{gym}/members/{ana}", new { notes = "x" }, Ct)).StatusCode.ShouldBe(write);
    }

    [Fact]
    public async Task Another_gyms_member_cant_be_found()
    {
        var (gym, owner) = await GymAsync("Owner");
        var (otherGym, _) = await GymAsync("Owner");
        var foreign = await MemberAsync(otherGym, "Ana", "Petrovska", "+38970111222");

        (await fixture.Api.ClientFor(owner).GetAsync(new Uri($"/api/v1/gyms/{gym}/members/{foreign}", UriKind.Relative), Ct))
            .ShouldBeProblem(HttpStatusCode.NotFound, "tenancy.member_not_found");
        (await fixture.Api.ClientFor(owner).GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/members", Ct)).GetProperty("totalCount").GetInt32().ShouldBe(0);
    }

    private async Task<List<Guid>> Ids(HttpClient client, Guid gym, string query) =>
        (await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/members?{query}", Ct))
            .GetProperty("items").EnumerateArray().Select(m => m.GetProperty("gymUserId").GetGuid()).ToList();

    private async Task<(Guid Gym, Guid UserId)> GymAsync(string role)
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var person = await TestData.AddPersonAsync(Admin, gym, roles: [role]);
        return (gym, person.UserId);
    }

    private async Task<Guid> MemberAsync(Guid gym, string first, string last, string phone, string status = "Active")
    {
        var userId = await AccountAsync(first, last, phone);
        return await TestData.AddUserToGymAsync(Admin, gym, userId, status, null, "Member");
    }

    private async Task<(Guid GymUserId, Guid UserId)> MemberWithUserAsync(Guid gym)
    {
        var userId = await AccountAsync("Ana", "Petrovska", "+38970111222");
        return (await TestData.AddUserToGymAsync(Admin, gym, userId, "Active", null, "Member"), userId);
    }

    private async Task StaffOnlyAsync(Guid gym) =>
        await TestData.AddUserToGymAsync(Admin, gym, await AccountAsync("Staff", "Only", "+38970000001"), "Active", null, "Trainer");

    private async Task<Guid> AccountAsync(string first, string last, string phone)
    {
        var identity = fixture.Api.Services.CreateScope().ServiceProvider.GetRequiredService<IIdentityApi>();
        return (await identity.CreateConfirmedAccountAsync(new NewAccount(
            $"{first.ToLowerInvariant()}-{Guid.NewGuid():N}@example.com", "correct horse battery", first, last, phone, new DateOnly(1995, 4, 12), "Female", "mk",
            "Marko", "+38970999888"), Ct))!.Value;
    }
}
