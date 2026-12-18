using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using LiftArena.SharedKernel.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.IntegrationTests;

/// <summary>#24 locations and hours, and #25 permissions: every role against these endpoints, location scope, 404 across gyms.</summary>
public class LocationTests(DatabaseFixture fixture)
{
    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly object Skopje = new { name = "Centar", address = "Partizanska 1", city = "Skopje", timeZone = "Europe/Skopje", maxCapacity = 80 };

    [Fact]
    public async Task Owner_adds_a_location_and_sets_its_hours()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var owner = await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"]);
        var client = fixture.Api.ClientFor(owner.UserId);

        var created = await client.PostAsJsonAsync($"/api/v1/gyms/{gym}/locations", Skopje, Ct);
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        var hours = await TestData.PutLocationHoursAsync(fixture.AdminConnectionString, client, gym, id, Week(
            Day("Saturday", ("08:00", "14:00")),
            Day("Monday", ("16:00", "22:00"), ("06:00", "12:00"))), Ct);
        hours.StatusCode.ShouldBe(HttpStatusCode.OK);

        var location = await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/locations/{id}", Ct);
        location.GetProperty("timeZone").GetString().ShouldBe("Europe/Skopje");
        location.GetProperty("maxCapacity").GetInt32().ShouldBe(80);
        Describe(location).ShouldBe(["Monday 06:00-12:00 16:00-22:00", "Saturday 08:00-14:00"], "Monday first, split hours in order; days not sent are closed");
    }

    [Fact]
    public async Task Hours_can_run_past_midnight_and_around_the_clock()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var owner = await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"]);
        var client = fixture.Api.ClientFor(owner.UserId);
        var id = await CreateLocationAsync(gym, owner.UserId, "Night owls");

        // Friday until 2 at night, Saturday from 06:00 (after Friday's interval has ended), Sunday 24 hours.
        var week = Week(Day("Friday", ("18:00", "02:00")), Day("Saturday", ("06:00", "23:00")), Day("Sunday", ("00:00", "00:00")));
        var response = await TestData.PutLocationHoursAsync(fixture.AdminConnectionString, client, gym, id, week, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        Describe(await response.Content.ReadFromJsonAsync<JsonElement>(Ct))
            .ShouldBe(["Friday 18:00-02:00", "Saturday 06:00-23:00", "Sunday 00:00-00:00"]);

        // 24/7: every day 00:00-00:00. Each ends exactly when the next begins, which is not an overlap.
        var allWeek = Week([.. new[] { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday" }.Select(d => Day(d, ("00:00", "00:00")))]);
        (await TestData.PutLocationHoursAsync(fixture.AdminConnectionString, client, gym, id, allWeek, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("Monday", "08:00", "14:00", "Monday", "12:00", "18:00")] // same day
    [InlineData("Friday", "18:00", "03:00", "Saturday", "02:00", "10:00")] // Friday night runs into Saturday's opening
    [InlineData("Sunday", "20:00", "02:00", "Monday", "01:00", "09:00")] // Sunday night runs into Monday (week wraps)
    public async Task Overlapping_intervals_are_refused(string day1, string opens1, string closes1, string day2, string opens2, string closes2)
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var owner = await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"]);
        var id = await CreateLocationAsync(gym, owner.UserId, "Centar");
        var week = day1 == day2
            ? Week(Day(day1, (opens1, closes1), (opens2, closes2)))
            : Week(Day(day1, (opens1, closes1)), Day(day2, (opens2, closes2)));

        (await TestData.PutLocationHoursAsync(fixture.AdminConnectionString, fixture.Api.ClientFor(owner.UserId), gym, id, week, Ct))
            .ShouldBeProblem(HttpStatusCode.BadRequest, "tenancy.hours_overlap");
    }

    [Fact]
    public async Task At_most_four_intervals_a_day()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var owner = await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"]);
        var id = await CreateLocationAsync(gym, owner.UserId, "Centar");
        var week = Week(Day("Monday", ("06:00", "07:00"), ("08:00", "09:00"), ("10:00", "11:00"), ("12:00", "13:00"), ("14:00", "15:00")));

        (await TestData.PutLocationHoursAsync(fixture.AdminConnectionString, fixture.Api.ClientFor(owner.UserId), gym, id, week, Ct))
            .ShouldBeProblem(HttpStatusCode.BadRequest, "tenancy.hours_too_many_intervals");
    }

    [Theory]
    [InlineData("Owner", HttpStatusCode.OK, HttpStatusCode.Created)]
    [InlineData("Manager", HttpStatusCode.OK, HttpStatusCode.Forbidden)]
    [InlineData("FrontDesk", HttpStatusCode.OK, HttpStatusCode.Forbidden)]
    [InlineData("Trainer", HttpStatusCode.OK, HttpStatusCode.Forbidden)]
    [InlineData("Specialist", HttpStatusCode.OK, HttpStatusCode.Forbidden)]
    [InlineData("Member", HttpStatusCode.Forbidden, HttpStatusCode.Forbidden)]
    public async Task Every_role_gets_what_its_permissions_allow(string role, HttpStatusCode list, HttpStatusCode create)
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var person = await TestData.AddPersonAsync(Admin, gym, roles: [role]);
        var client = fixture.Api.ClientFor(person.UserId);

        (await client.GetAsync(new Uri($"/api/v1/gyms/{gym}/locations", UriKind.Relative), Ct)).StatusCode.ShouldBe(list);
        var post = await client.PostAsJsonAsync($"/api/v1/gyms/{gym}/locations", Skopje, Ct);
        post.StatusCode.ShouldBe(create);
        if (create == HttpStatusCode.Forbidden)
        {
            post.ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");
        }
    }

    [Fact]
    public async Task A_manager_sets_hours_only_at_their_own_locations()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var owner = await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"]);
        var manager = await TestData.AddPersonAsync(Admin, gym, roles: ["Manager"]);
        var desk = await TestData.AddPersonAsync(Admin, gym, roles: ["FrontDesk"]);
        var centar = await CreateLocationAsync(gym, owner.UserId, "Centar");
        var aerodrom = await CreateLocationAsync(gym, owner.UserId, "Aerodrom");
        await TestData.AssignLocationAsync(Admin, gym, manager.GymUserId, centar);
        await TestData.AssignLocationAsync(Admin, gym, desk.GymUserId, centar);
        var week = Week(Day("Monday", ("07:00", "21:00")));

        (await TestData.PutLocationHoursAsync(fixture.AdminConnectionString, fixture.Api.ClientFor(manager.UserId), gym, centar, week, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        (await TestData.PutLocationHoursAsync(fixture.AdminConnectionString, fixture.Api.ClientFor(manager.UserId), gym, aerodrom, week, Ct))
            .ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");
        (await TestData.PutLocationHoursAsync(fixture.AdminConnectionString, fixture.Api.ClientFor(desk.UserId), gym, centar, week, Ct))
            .ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");
    }

    [Fact]
    public async Task Another_gyms_location_is_not_found()
    {
        var gymA = await TestData.CreateGymAsync(Admin);
        var gymB = await TestData.CreateGymAsync(Admin);
        var ownerA = await TestData.AddPersonAsync(Admin, gymA, roles: ["Owner"]);
        var ownerB = await TestData.AddPersonAsync(Admin, gymB, roles: ["Owner"]);
        var locationOfB = await CreateLocationAsync(gymB, ownerB.UserId, "B's place");

        // Through gym A's URL: the location exists, but not in this gym, so it can't be found (query filter + RLS).
        (await fixture.Api.ClientFor(ownerA.UserId).GetAsync(new Uri($"/api/v1/gyms/{gymA}/locations/{locationOfB}", UriKind.Relative), Ct))
            .ShouldBeProblem(HttpStatusCode.NotFound, "tenancy.location_not_found");
        var listA = await fixture.Api.ClientFor(ownerA.UserId).GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gymA}/locations", Ct);
        listA.GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task Invalid_time_zone_and_hours_are_refused_with_codes()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var owner = await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"]);
        var client = fixture.Api.ClientFor(owner.UserId);

        var badZone = await client.PostAsJsonAsync($"/api/v1/gyms/{gym}/locations", new { name = "X", timeZone = "Central European Standard Time" }, Ct);
        badZone.ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");
        (await badZone.Content.ReadAsStringAsync(Ct)).ShouldContain("tenancy.time_zone_invalid");

        var id = await CreateLocationAsync(gym, owner.UserId, "Centar");
        var unreadable = await TestData.PutLocationHoursAsync(fixture.AdminConnectionString, client, gym, id, Week(Day("Monday", ("7am", "25:00"))), Ct);
        unreadable.ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");
        (await unreadable.Content.ReadAsStringAsync(Ct)).ShouldContain("tenancy.hours_invalid");

        var twice = await TestData.PutLocationHoursAsync(fixture.AdminConnectionString, client, gym, id, Week(Day("Monday", ("07:00", "12:00")), Day("Monday", ("14:00", "20:00"))), Ct);
        (await twice.Content.ReadAsStringAsync(Ct)).ShouldContain("tenancy.hours_invalid", customMessage: "a day appears once; split hours go in its intervals");
    }

    [Fact]
    public async Task Two_people_editing_the_same_location_cannot_overwrite_each_other()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var owner = await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"]);
        var client = fixture.Api.ClientFor(owner.UserId);
        var id = await CreateLocationAsync(gym, owner.UserId, "Centar");
        var loaded = await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/locations/{id}", Ct);
        var version = loaded.GetProperty("version").GetUInt32();

        HttpRequestMessage Edit(string name, uint? ifMatch)
        {
            var request = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/gyms/{gym}/locations/{id}") { Content = JsonContent.Create(new { name }) };
            if (ifMatch is { } v)
            {
                request.Headers.TryAddWithoutValidation("If-Match", $"\"{v}\"");
            }

            return request;
        }

        (await client.SendAsync(Edit("No version", null), Ct)).ShouldBeProblem(HttpStatusCode.PreconditionRequired, "common.precondition_required");
        var first = await client.SendAsync(Edit("Centar 1", version), Ct);
        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await first.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("version").GetUInt32().ShouldNotBe(version);
        (await client.SendAsync(Edit("Centar 2", version), Ct)).ShouldBeProblem(HttpStatusCode.PreconditionFailed, "common.precondition_failed");

        // Saving hours moves the version too, so an edit loaded before them is refused.
        var current = (await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/locations/{id}", Ct)).GetProperty("version").GetUInt32();
        (await TestData.PutLocationHoursAsync(Admin, client, gym, id, Week(Day("Monday", ("07:00", "21:00"))), Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.SendAsync(Edit("Centar 3", current), Ct)).ShouldBeProblem(HttpStatusCode.PreconditionFailed, "common.precondition_failed");
        (await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/locations/{id}", Ct)).GetProperty("name").GetString().ShouldBe("Centar 1");
    }

    [Fact]
    public async Task Closing_a_location_keeps_it_for_history()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var owner = await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"]);
        var client = fixture.Api.ClientFor(owner.UserId);
        var id = await CreateLocationAsync(gym, owner.UserId, "Old branch");

        (await client.DeleteAsync(new Uri($"/api/v1/gyms/{gym}/locations/{id}", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var location = await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/locations/{id}", Ct);
        location.GetProperty("isActive").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task My_access_lists_my_permissions()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var desk = await TestData.AddPersonAsync(Admin, gym, roles: ["FrontDesk"]);

        var access = await fixture.Api.ClientFor(desk.UserId).GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/me", Ct);

        var permissions = access.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()).ToList();
        permissions.ShouldContain(Permissions.CheckInsScan);
        permissions.ShouldNotContain(Permissions.LocationsManage);
    }

    [Fact]
    public void Every_gym_endpoint_declares_a_permission()
    {
        // So nobody can add a gym endpoint and forget to say who may use it. GET /me is open to anyone in the gym;
        // JoinGym is for people who aren't in the gym yet (outside the tenant check; the handler checks the gym).
        var open = new HashSet<string>(StringComparer.Ordinal) { "GetMyGymAccess", "JoinGym" };
        var endpoints = fixture.Api.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText?.StartsWith("/api/v1/gyms/{gymId", StringComparison.Ordinal) == true)
            .ToList();

        endpoints.ShouldNotBeEmpty();
        var missing = endpoints
            .Where(e => e.Metadata.GetMetadata<RequiredPermission>() is null)
            .Where(e => !open.Contains(e.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName ?? ""))
            .Select(e => $"{e.DisplayName}")
            .ToList();
        missing.ShouldBeEmpty();
    }

    [Fact]
    public async Task Admin_policy_needs_the_platform_admin_flag()
    {
        var authorization = fixture.Api.Services.GetRequiredService<IAuthorizationService>();
        static ClaimsPrincipal User(params Claim[] claims) => new(new ClaimsIdentity([new Claim("sub", Guid.NewGuid().ToString()), .. claims], "Test"));

        (await authorization.AuthorizeAsync(User(), AuthorizationPolicies.PlatformAdmin)).Succeeded.ShouldBeFalse();
        (await authorization.AuthorizeAsync(User(new Claim("platform_admin", "true")), AuthorizationPolicies.PlatformAdmin)).Succeeded.ShouldBeTrue();
    }

    private static object Week(params object[] days) => new { days };

    private static object Day(string dayOfWeek, params (string Opens, string Closes)[] intervals) =>
        new { dayOfWeek, intervals = intervals.Select(i => new { opensTimeLocal = i.Opens, closesTimeLocal = i.Closes }).ToArray() };

    private static List<string> Describe(JsonElement location) =>
        [.. location.GetProperty("hours").EnumerateArray().Select(d =>
            $"{d.GetProperty("dayOfWeek").GetString()} " + string.Join(' ', d.GetProperty("intervals").EnumerateArray()
                .Select(i => $"{i.GetProperty("opensTimeLocal").GetString()}-{i.GetProperty("closesTimeLocal").GetString()}")))];

    private async Task<Guid> CreateLocationAsync(Guid gym, Guid ownerUserId, string name)
    {
        var response = await fixture.Api.ClientFor(ownerUserId)
            .PostAsJsonAsync($"/api/v1/gyms/{gym}/locations", new { name, timeZone = "Europe/Skopje" }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }
}
