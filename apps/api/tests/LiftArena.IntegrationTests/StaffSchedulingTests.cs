using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LiftArena.Identity.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.IntegrationTests;

/// <summary>#121: staff profile, the appointment services someone offers, weekly availability, and providers for members.</summary>
public class StaffSchedulingTests(DatabaseFixture fixture)
{
    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_trainer_writes_their_own_profile_but_not_a_colleagues_and_managers_write_anyones()
    {
        var w = await WorldAsync();
        var trainer = Client(w.Trainer.UserId);
        var url = $"/api/v1/gyms/{w.Gym}/staff/{w.Trainer.GymUserId}/profile";

        var saved = await trainer.PutAsJsonAsync(url, new { bio = "  Strength coach.  ", specialties = new[] { "Strength", " Rehab ", "strength" }, isBookable = true }, Ct);
        saved.StatusCode.ShouldBe(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(Ct));
        var body = await saved.Content.ReadFromJsonAsync<JsonElement>(Ct);
        body.GetProperty("bio").GetString().ShouldBe("Strength coach.");
        body.GetProperty("specialties").EnumerateArray().Select(s => s.GetString()).ShouldBe(["Strength", "Rehab"], "trimmed, duplicates dropped");
        body.GetProperty("maxSemiPersonalClients").GetInt32().ShouldBe(15, "the trainer's own client limit is untouched");

        (await trainer.PutAsJsonAsync($"/api/v1/gyms/{w.Gym}/staff/{w.Specialist.GymUserId}/profile", new { bio = "Hacked", specialties = Array.Empty<string>(), isBookable = false }, Ct))
            .ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");
        (await trainer.PutAsJsonAsync($"/api/v1/gyms/{w.Gym}/staff/{w.Trainer.GymUserId}/client-limit", new { maxSemiPersonalClients = 50 }, Ct))
            .ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");
        (await Client(w.Manager.UserId).PutAsJsonAsync(url, new { bio = (string?)null, specialties = Array.Empty<string>(), isBookable = false }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        (await trainer.PutAsJsonAsync(url, new { specialties = Enumerable.Repeat("x", 11).ToArray(), isBookable = true }, Ct))
            .ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");

        // A member reads it (to choose a trainer) but can't write it; a member isn't staff, so has no profile.
        var member = Client(w.Member.UserId);
        (await member.GetFromJsonAsync<JsonElement>(url, Ct)).GetProperty("isBookable").GetBoolean().ShouldBeFalse();
        (await member.PutAsJsonAsync(url, new { specialties = Array.Empty<string>(), isBookable = true }, Ct)).ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");
        (await member.GetAsync(new Uri($"/api/v1/gyms/{w.Gym}/staff/{w.Member.GymUserId}/profile", UriKind.Relative), Ct))
            .ShouldBeProblem(HttpStatusCode.NotFound, "tenancy.staff_not_found");
    }

    [Fact]
    public async Task Staff_offer_appointment_services_and_members_see_only_bookable_providers()
    {
        var w = await WorldAsync();
        var owner = Client(w.Owner.UserId);
        var pt = await ServiceAsync(owner, w.Gym, "Personal training", "Appointment");
        var massage = await ServiceAsync(owner, w.Gym, "Massage", "Appointment");
        var classes = await ServiceAsync(owner, w.Gym, "Group classes", "Class");

        var offered = await Client(w.Trainer.UserId).PutAsJsonAsync($"/api/v1/gyms/{w.Gym}/staff/{w.Trainer.GymUserId}/services", new { serviceIds = new[] { pt, pt } }, Ct);
        offered.StatusCode.ShouldBe(HttpStatusCode.OK, await offered.Content.ReadAsStringAsync(Ct));
        (await offered.Content.ReadFromJsonAsync<JsonElement>(Ct)).EnumerateArray().Select(s => s.GetProperty("name").GetString()).ShouldBe(["Personal training"]);
        (await owner.PutAsJsonAsync($"/api/v1/gyms/{w.Gym}/staff/{w.Specialist.GymUserId}/services", new { serviceIds = new[] { massage, pt } }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await owner.PutAsJsonAsync($"/api/v1/gyms/{w.Gym}/staff/{w.Specialist.GymUserId}/services", new { serviceIds = new[] { classes } }, Ct))
            .ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");

        var member = Client(w.Member.UserId);
        Names(await member.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{w.Gym}/services/{pt}/providers", Ct)).ShouldBe(["Elena", "Marko"]);

        // Not bookable, or no longer staff: gone from the list.
        await owner.PutAsJsonAsync($"/api/v1/gyms/{w.Gym}/staff/{w.Specialist.GymUserId}/profile", new { specialties = Array.Empty<string>(), isBookable = false }, Ct);
        Names(await member.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{w.Gym}/services/{pt}/providers", Ct)).ShouldBe(["Marko"]);
        await TestData.ExecuteAsync(Admin, "UPDATE tenancy.gym_users SET status = 'Left' WHERE id = $1", w.Trainer.GymUserId);
        (await member.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{w.Gym}/services/{pt}/providers", Ct)).GetArrayLength().ShouldBe(0);

        (await member.GetAsync(new Uri($"/api/v1/gyms/{w.Gym}/services/{classes}/providers", UriKind.Relative), Ct))
            .ShouldBeProblem(HttpStatusCode.NotFound, "scheduling.service_not_found");
    }

    [Fact]
    public async Task Weekly_availability_is_saved_as_a_whole_only_where_the_person_works()
    {
        var w = await WorldAsync();
        var trainer = Client(w.Trainer.UserId);
        var url = $"/api/v1/gyms/{w.Gym}/staff/{w.Trainer.GymUserId}/availability";
        object Interval(Guid location, string day, string start, string end, string? from = null) =>
            new { locationId = location, dayOfWeek = day, startTimeLocal = start, endTimeLocal = end, validFrom = from };

        var saved = await trainer.PutAsJsonAsync(url, new
        {
            intervals = new[] { Interval(w.Centar, "Tuesday", "16:00", "20:00"), Interval(w.Centar, "Monday", "16:00", "20:00"), Interval(w.Centar, "Monday", "07:00", "12:00", "2027-01-01") },
        }, Ct);
        saved.StatusCode.ShouldBe(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(Ct));
        (await saved.Content.ReadFromJsonAsync<JsonElement>(Ct)).EnumerateArray()
            .Select(i => $"{i.GetProperty("dayOfWeek").GetString()} {i.GetProperty("startTimeLocal").GetString()}-{i.GetProperty("endTimeLocal").GetString()}")
            .ShouldBe(["Monday 07:00-12:00", "Monday 16:00-20:00", "Tuesday 16:00-20:00"], "Monday first, by start time");

        await ShouldRefuseAsync(trainer.PutAsJsonAsync(url, new { intervals = new[] { Interval(w.Aerodrom, "Monday", "07:00", "12:00") } }, Ct), "scheduling.availability_location_invalid");
        await ShouldRefuseAsync(trainer.PutAsJsonAsync(url, new { intervals = new[] { Interval(w.Centar, "Monday", "07:00", "12:00"), Interval(w.Centar, "Monday", "11:00", "13:00") } }, Ct), "scheduling.availability_overlap");
        await ShouldRefuseAsync(trainer.PutAsJsonAsync(url, new { intervals = new[] { Interval(w.Centar, "Monday", "7am", "12:00") } }, Ct), "scheduling.availability_time_invalid");
        (await trainer.GetFromJsonAsync<JsonElement>(url, Ct)).GetArrayLength().ShouldBe(3, "refused weeks change nothing");

        // Replaced as a whole; an empty week clears it. Others read it, only self / managers write it.
        (await trainer.PutAsJsonAsync(url, new { intervals = new[] { Interval(w.Centar, "Friday", "09:00", "11:00") } }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await Client(w.Member.UserId).GetFromJsonAsync<JsonElement>(url, Ct)).GetArrayLength().ShouldBe(1);
        (await Client(w.Specialist.UserId).PutAsJsonAsync(url, new { intervals = Array.Empty<object>() }, Ct)).ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");
        (await Client(w.Manager.UserId).PutAsJsonAsync(url, new { intervals = Array.Empty<object>() }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await trainer.GetFromJsonAsync<JsonElement>(url, Ct)).GetArrayLength().ShouldBe(0);

        // An owner works at every open location.
        var ownerUrl = $"/api/v1/gyms/{w.Gym}/staff/{w.Owner.GymUserId}/availability";
        (await Client(w.Owner.UserId).PutAsJsonAsync(ownerUrl, new { intervals = new[] { Interval(w.Aerodrom, "Monday", "07:00", "12:00") } }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Another_gyms_staff_dont_exist_here()
    {
        var w = await WorldAsync();
        var other = await WorldAsync();
        var owner = Client(w.Owner.UserId);
        (await owner.GetAsync(new Uri($"/api/v1/gyms/{w.Gym}/staff/{other.Trainer.GymUserId}/profile", UriKind.Relative), Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "tenancy.staff_not_found");
        (await owner.GetAsync(new Uri($"/api/v1/gyms/{w.Gym}/staff/{other.Trainer.GymUserId}/availability", UriKind.Relative), Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "scheduling.staff_not_found");
        (await owner.PutAsJsonAsync($"/api/v1/gyms/{w.Gym}/staff/{other.Trainer.GymUserId}/services", new { serviceIds = Array.Empty<Guid>() }, Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "scheduling.staff_not_found");
    }

    private sealed record World(
        Guid Gym, Guid Centar, Guid Aerodrom, TestData.Member Owner, TestData.Member Manager, TestData.Member Trainer, TestData.Member Specialist, TestData.Member Member);

    private async Task<World> WorldAsync()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var centar = await LocationAsync(gym, "Centar");
        var aerodrom = await LocationAsync(gym, "Aerodrom");
        var owner = await PersonAsync(gym, "Vasil", "Owner");
        var manager = await PersonAsync(gym, "Ana", "Manager");
        var trainer = await PersonAsync(gym, "Marko", "Trainer");
        var specialist = await PersonAsync(gym, "Elena", "Specialist");
        var member = await PersonAsync(gym, "Sara", "Member");
        await TestData.AssignLocationAsync(Admin, gym, trainer.GymUserId, centar);
        await TestData.AssignLocationAsync(Admin, gym, specialist.GymUserId, centar);
        return new World(gym, centar, aerodrom, owner, manager, trainer, specialist, member);
    }

    /// <summary>A person with a real account (providers show their name), in the gym with one role.</summary>
    private async Task<TestData.Member> PersonAsync(Guid gym, string firstName, string role)
    {
        var identity = fixture.Api.Services.CreateScope().ServiceProvider.GetRequiredService<IIdentityApi>();
        var userId = (await identity.CreateConfirmedAccountAsync(new NewAccount(
            $"{firstName.ToLowerInvariant()}-{Guid.NewGuid():N}@example.com", "correct horse battery", firstName, "Test", "+38970000000",
            new DateOnly(1990, 1, 1), "Female", "en", "Someone", "+38970999888"), Ct))!.Value;
        return new TestData.Member(gym, userId, await TestData.AddUserToGymAsync(Admin, gym, userId, "Active", null, role));
    }

    private async Task<Guid> LocationAsync(Guid gym, string name)
    {
        var id = Guid.CreateVersion7();
        await TestData.ExecuteAsync(Admin,
            "INSERT INTO tenancy.locations (id, gym_id, name, time_zone, is_active, created_at, updated_at) VALUES ($1, $2, $3, 'Europe/Skopje', true, now(), now())", id, gym, name);
        return id;
    }

    private HttpClient Client(Guid userId) => fixture.Api.ClientFor(userId);

    private async Task<Guid> ServiceAsync(HttpClient client, Guid gym, string name, string kind)
    {
        var response = await client.PostAsJsonAsync($"/api/v1/gyms/{gym}/services", new { name, kind }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private static List<string?> Names(JsonElement providers) => [.. providers.EnumerateArray().Select(p => p.GetProperty("firstName").GetString())];

    private async Task ShouldRefuseAsync(Task<HttpResponseMessage> request, string code)
    {
        var response = await request;
        response.ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");
        (await response.Content.ReadAsStringAsync(Ct)).ShouldContain(code);
    }
}
