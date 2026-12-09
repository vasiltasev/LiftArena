using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LiftArena.Identity.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace LiftArena.IntegrationTests;

/// <summary>#27 / #28: finding gyms, the public page data, public offers, joining as a member, and the public-read policy.</summary>
public class DiscoveryTests(DatabaseFixture fixture)
{
    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Search_finds_operating_gyms_with_an_open_location_by_name_or_city()
    {
        var tag = $"zz{Guid.NewGuid():N}"[..12];
        var open = await GymAsync($"{tag} Iron", "Active", city: "Bitola");
        var noLocation = await GymAsync($"{tag} Empty", "Active", city: null);
        var suspended = await GymAsync($"{tag} Closed", "Suspended", city: "Bitola");
        var expired = await GymAsync($"{tag} Old trial", "Trial", city: "Bitola", trialEndsAt: DateTimeOffset.UtcNow.AddDays(-1));
        var trial = await GymAsync($"{tag} New trial", "Trial", city: $"{tag}town", trialEndsAt: DateTimeOffset.UtcNow.AddDays(5));
        var client = fixture.Api.ClientFor(null);

        var byName = await client.GetFromJsonAsync<JsonElement>($"/api/v1/public/gyms?search={tag}", Ct);
        byName.GetProperty("items").EnumerateArray().Select(g => g.GetProperty("id").GetGuid()).ShouldBe([trial, open], ignoreOrder: true);
        byName.GetProperty("totalCount").GetInt32().ShouldBe(2);
        _ = (noLocation, suspended, expired);

        var byCity = await client.GetFromJsonAsync<JsonElement>($"/api/v1/public/gyms?city={tag}TOWN", Ct);
        var only = byCity.GetProperty("items").EnumerateArray().Single();
        only.GetProperty("id").GetGuid().ShouldBe(trial);
        only.GetProperty("cities").EnumerateArray().Select(c => c.GetString()).ShouldBe([$"{tag}town"]);
    }

    [Fact]
    public async Task Wildcards_typed_in_search_are_plain_letters() =>
        (await fixture.Api.ClientFor(null).GetFromJsonAsync<JsonElement>("/api/v1/public/gyms?search=%25_%25", Ct))
            .GetProperty("totalCount").GetInt32().ShouldBe(0);

    [Fact]
    public async Task The_public_gym_shows_open_locations_with_hours_and_active_offers()
    {
        var (gym, slug, owner) = await GymWithOwnerAsync();
        var location = await LocationAsync(gym, "Centar", "Skopje", active: true);
        await LocationAsync(gym, "Closed one", "Skopje", active: false);
        await TestData.ExecuteAsync(Admin,
            "INSERT INTO tenancy.location_hours (location_id, gym_id, day_of_week, opens_time_local, closes_time_local, created_at, updated_at) VALUES ($1, $2, 'Monday', '06:00', '22:00', now(), now())",
            location, gym);
        var client = fixture.Api.ClientFor(owner);
        (await client.PostAsync(new Uri($"/api/v1/gyms/{gym}/catalog/starter-template", UriKind.Relative), null, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var archiveMe = (await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/plans", Ct))[0].GetProperty("id").GetGuid();
        await client.PostAsync(new Uri($"/api/v1/gyms/{gym}/plans/{archiveMe}/archive", UriKind.Relative), null, Ct);

        var page = await fixture.Api.ClientFor(null).GetFromJsonAsync<JsonElement>($"/api/v1/public/gyms/{slug}", Ct);
        var locations = page.GetProperty("locations").EnumerateArray().ToList();
        locations.Select(l => l.GetProperty("name").GetString()).ShouldBe(["Centar"]);
        locations[0].GetProperty("hours")[0].GetProperty("intervals")[0].GetProperty("opensTimeLocal").GetString().ShouldBe("06:00");

        var offers = await fixture.Api.ClientFor(null).GetFromJsonAsync<JsonElement>($"/api/v1/public/gyms/{slug}/offers", Ct);
        offers.GetArrayLength().ShouldBe(3, "4 from the template, 1 archived");
        offers.EnumerateArray().Select(o => o.GetProperty("price").GetProperty("amount").GetInt64()).ShouldBeInOrder(SortDirection.Ascending);

        (await fixture.Api.ClientFor(null).GetAsync(new Uri("/api/v1/public/gyms/no-such-gym-here/offers", UriKind.Relative), Ct))
            .ShouldBeProblem(HttpStatusCode.NotFound, "tenancy.gym_not_found");
    }

    [Fact]
    public async Task A_person_joins_as_a_member_without_buying_and_joining_again_changes_nothing()
    {
        var (gym, _, _) = await GymWithOwnerAsync();
        await LocationAsync(gym, "Centar", "Skopje", active: true);
        var person = await AccountAsync(withEmergencyContact: true);
        var client = fixture.Api.ClientFor(person);

        var joined = await client.PostAsync(new Uri($"/api/v1/gyms/{gym}/join", UriKind.Relative), null, Ct);
        joined.StatusCode.ShouldBe(HttpStatusCode.OK, await joined.Content.ReadAsStringAsync(Ct));
        (await client.PostAsync(new Uri($"/api/v1/gyms/{gym}/join", UriKind.Relative), null, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var access = await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/me", Ct);
        access.GetProperty("roles").EnumerateArray().Select(r => r.GetString()).ShouldBe(["Member"]);
        (await client.GetFromJsonAsync<JsonElement>("/api/v1/me/gyms", Ct)).GetArrayLength().ShouldBe(1, "one presence, not two");
    }

    [Fact]
    public async Task Joining_needs_an_emergency_contact_a_visible_gym_and_an_active_presence()
    {
        var (gym, _, _) = await GymWithOwnerAsync();
        var hidden = await GymAsync($"hidden-{Guid.NewGuid():N}"[..20], "Suspended", city: "Skopje");
        var noContact = await AccountAsync(withEmergencyContact: false);
        var suspended = await AccountAsync(withEmergencyContact: true);
        await TestData.AddUserToGymAsync(Admin, gym, suspended, "Suspended", null, "Member");

        (await fixture.Api.ClientFor(noContact).PostAsync(new Uri($"/api/v1/gyms/{gym}/join", UriKind.Relative), null, Ct))
            .ShouldBeProblem(HttpStatusCode.Conflict, "tenancy.emergency_contact_required");
        (await fixture.Api.ClientFor(suspended).PostAsync(new Uri($"/api/v1/gyms/{gym}/join", UriKind.Relative), null, Ct))
            .ShouldBeProblem(HttpStatusCode.Forbidden, "tenancy.membership_suspended");
        (await fixture.Api.ClientFor(suspended).PostAsync(new Uri($"/api/v1/gyms/{hidden}/join", UriKind.Relative), null, Ct))
            .ShouldBeProblem(HttpStatusCode.NotFound, "tenancy.gym_not_found");
        (await fixture.Api.ClientFor(null).PostAsync(new Uri($"/api/v1/gyms/{gym}/join", UriKind.Relative), null, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Public_read_covers_only_open_locations_and_branding_never_people()
    {
        var (gym, _, _) = await GymWithOwnerAsync();
        var open = await LocationAsync(gym, "Open", "Skopje", active: true);
        var closed = await LocationAsync(gym, "Closed", "Skopje", active: false);

        // The app's own database role, no gym selected: what row-level security alone allows.
        await using var dataSource = NpgsqlDataSource.Create(fixture.AppConnectionString);
        await using var connection = await dataSource.OpenConnectionAsync(Ct);
        await using (var reset = new NpgsqlCommand("SELECT set_config('app.current_gym_id', '', false), set_config('app.current_user_id', '', false)", connection))
        {
            await reset.ExecuteNonQueryAsync(Ct);
        }

        async Task<long> CountAsync(string sql)
        {
            await using var command = new NpgsqlCommand(sql, connection);
            command.Parameters.Add(new NpgsqlParameter { Value = gym });
            return (long)(await command.ExecuteScalarAsync(Ct))!;
        }

        (await CountAsync("SELECT count(*) FROM tenancy.locations WHERE gym_id = $1")).ShouldBe(1, "the open one only");
        (await CountAsync("SELECT count(*) FROM tenancy.gym_users WHERE gym_id = $1")).ShouldBe(0, "people stay isolated");
        (await CountAsync("SELECT count(*) FROM tenancy.gym_user_roles WHERE gym_id = $1")).ShouldBe(0);
        (await CountAsync("SELECT count(*) FROM billing.plans WHERE gym_id = $1")).ShouldBe(0);
        _ = (open, closed);

        // Reading is all it allows: writing another gym's location is still refused.
        await using var update = new NpgsqlCommand("UPDATE tenancy.locations SET name = 'hacked' WHERE gym_id = $1", connection);
        update.Parameters.Add(new NpgsqlParameter { Value = gym });
        (await update.ExecuteNonQueryAsync(Ct)).ShouldBe(0);
    }

    private async Task<(Guid Gym, string Slug, Guid Owner)> GymWithOwnerAsync()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var owner = await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"]);
        return (gym, $"test-{gym:N}", owner.UserId);
    }

    private async Task<Guid> GymAsync(string name, string status, string? city, DateTimeOffset? trialEndsAt = null)
    {
        var gym = Guid.CreateVersion7();
        await TestData.ExecuteAsync(Admin,
            "INSERT INTO tenancy.gyms (id, slug, name, status, trial_ends_at, created_at, updated_at) VALUES ($1, $2, $3, $4, $5, now(), now())",
            gym, $"g-{gym:N}", name, status, (object?)trialEndsAt ?? DBNull.Value);
        if (city is not null)
        {
            await LocationAsync(gym, "Main", city, active: true);
        }

        return gym;
    }

    private async Task<Guid> LocationAsync(Guid gym, string name, string city, bool active)
    {
        var id = Guid.CreateVersion7();
        await TestData.ExecuteAsync(Admin,
            "INSERT INTO tenancy.locations (id, gym_id, name, city, time_zone, is_active, created_at, updated_at) VALUES ($1, $2, $3, $4, 'Europe/Skopje', $5, now(), now())",
            id, gym, name, city, active);
        return id;
    }

    private async Task<Guid> AccountAsync(bool withEmergencyContact)
    {
        var identity = fixture.Api.Services.CreateScope().ServiceProvider.GetRequiredService<IIdentityApi>();
        return (await identity.CreateConfirmedAccountAsync(new NewAccount(
            $"m-{Guid.NewGuid():N}@example.com", "correct horse battery", "Ana", "Petrovska", "+38970123456", new DateOnly(1995, 4, 12), "Female", "mk",
            withEmergencyContact ? "Marko" : null, withEmergencyContact ? "+38970999888" : null), Ct))!.Value;
    }
}
