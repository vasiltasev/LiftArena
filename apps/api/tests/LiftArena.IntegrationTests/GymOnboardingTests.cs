using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LiftArena.SharedKernel.Auditing;

namespace LiftArena.IntegrationTests;

/// <summary>#22: creating a gym, slugs, the trial limit, gym details, settings with ETags and the setup checklist.</summary>
public class GymOnboardingTests(DatabaseFixture fixture)
{
    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string NewSlug() => $"gym-{Guid.NewGuid():N}"[..20];

    private static object NewGym(string slug) => new { name = "  Iron Peak Aerodrom ", slug, defaultTimeZone = "Europe/Skopje", defaultLanguage = "mk" };

    [Fact]
    public async Task Creating_a_gym_makes_me_its_owner_on_a_14_day_trial()
    {
        var userId = Guid.CreateVersion7();
        var client = fixture.Api.ClientFor(userId);
        var slug = NewSlug();

        var response = await client.PostAsJsonAsync("/api/v1/gyms", NewGym(slug), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        var gym = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var gymId = gym.GetProperty("id").GetGuid();
        response.Headers.Location!.ToString().ShouldBe($"/api/v1/gyms/{gymId}");
        gym.GetProperty("name").GetString().ShouldBe("Iron Peak Aerodrom", "trimmed");
        gym.GetProperty("status").GetString().ShouldBe("Trial");
        gym.GetProperty("currency").GetString().ShouldBe("MKD");
        gym.GetProperty("trialEndsAt").GetDateTimeOffset().ShouldBe(DateTimeOffset.UtcNow.AddDays(14), TimeSpan.FromMinutes(1));

        // Saved through the app role under row-level security, then readable as the new Owner.
        var access = await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gymId}/me", Ct);
        access.GetProperty("roles").EnumerateArray().Select(r => r.GetString()).ShouldBe(["Owner"]);

        var myGyms = await client.GetFromJsonAsync<JsonElement>("/api/v1/me/gyms", Ct);
        myGyms.EnumerateArray().Single().GetProperty("slug").GetString().ShouldBe(slug);

        var settings = await client.GetAsync(new Uri($"/api/v1/gyms/{gymId}/settings", UriKind.Relative), Ct);
        settings.Headers.ETag!.Tag.ShouldNotBe("\"0\"", "the settings row is created with the gym");
        (await settings.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("settings").GetProperty("autoCheckoutMinutes").GetInt32().ShouldBe(120);

        (await client.GetAsync(new Uri($"/api/v1/public/gyms/{slug}", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Each_address_belongs_to_one_gym()
    {
        var slug = NewSlug();
        (await fixture.Api.ClientFor(Guid.CreateVersion7()).PostAsJsonAsync("/api/v1/gyms", NewGym(slug), Ct)).StatusCode.ShouldBe(HttpStatusCode.Created);

        (await fixture.Api.ClientFor(Guid.CreateVersion7()).PostAsJsonAsync("/api/v1/gyms", NewGym(slug), Ct))
            .ShouldBeProblem(HttpStatusCode.Conflict, "tenancy.slug_taken");
    }

    [Theory]
    [InlineData("Iron Peak", "tenancy.slug_invalid")]
    [InlineData("ајрон-пик", "tenancy.slug_invalid")]
    [InlineData("ab", "tenancy.slug_invalid")]
    [InlineData("iron--peak", "tenancy.slug_invalid")]
    [InlineData("admin", "tenancy.slug_reserved")]
    public async Task Addresses_must_be_latin_and_not_reserved(string slug, string code)
    {
        var response = await fixture.Api.ClientFor(Guid.CreateVersion7()).PostAsJsonAsync("/api/v1/gyms", NewGym(slug), Ct);

        response.ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");
        (await response.Content.ReadAsStringAsync(Ct)).ShouldContain(code);
    }

    [Fact]
    public async Task Time_zone_and_language_are_checked()
    {
        var response = await fixture.Api.ClientFor(Guid.CreateVersion7()).PostAsJsonAsync("/api/v1/gyms",
            new { name = "X gym", slug = NewSlug(), defaultTimeZone = "Central European Standard Time", defaultLanguage = "de" }, Ct);

        var body = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, body);
        body.ShouldContain("tenancy.time_zone_invalid");
        body.ShouldContain("tenancy.language_invalid");
    }

    [Fact]
    public async Task Nobody_owns_more_than_two_gyms_on_a_free_trial()
    {
        var client = fixture.Api.ClientFor(Guid.CreateVersion7());
        (await client.PostAsJsonAsync("/api/v1/gyms", NewGym(NewSlug()), Ct)).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await client.PostAsJsonAsync("/api/v1/gyms", NewGym(NewSlug()), Ct)).StatusCode.ShouldBe(HttpStatusCode.Created);

        (await client.PostAsJsonAsync("/api/v1/gyms", NewGym(NewSlug()), Ct)).ShouldBeProblem(HttpStatusCode.Conflict, "tenancy.too_many_trial_gyms");
    }

    [Fact]
    public async Task Paying_gyms_and_gyms_where_I_am_not_owner_dont_count_towards_the_trial_limit()
    {
        var userId = Guid.CreateVersion7();
        var paid = await TestData.CreateGymAsync(Admin); // status Active
        await TestData.AddUserToGymAsync(Admin, paid, userId, "Active", null, "Owner");
        var trialAsTrainer = await TestData.CreateGymAsync(Admin);
        await TestData.ExecuteAsync(Admin, "UPDATE tenancy.gyms SET status = 'Trial', trial_ends_at = now() + interval '1 day' WHERE id = $1", trialAsTrainer);
        await TestData.AddUserToGymAsync(Admin, trialAsTrainer, userId, "Active", null, "Trainer");
        var client = fixture.Api.ClientFor(userId);

        (await client.PostAsJsonAsync("/api/v1/gyms", NewGym(NewSlug()), Ct)).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await client.PostAsJsonAsync("/api/v1/gyms", NewGym(NewSlug()), Ct)).StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Creating_a_gym_needs_a_signed_in_user() =>
        (await fixture.Api.ClientFor(null).PostAsJsonAsync("/api/v1/gyms", NewGym(NewSlug()), Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

    [Fact]
    public async Task The_wizard_can_check_an_address_while_typing()
    {
        var taken = NewSlug();
        var client = fixture.Api.ClientFor(Guid.CreateVersion7());
        (await client.PostAsJsonAsync("/api/v1/gyms", NewGym(taken), Ct)).StatusCode.ShouldBe(HttpStatusCode.Created);

        async Task<(bool Available, string? Reason)> Check(string slug)
        {
            var body = await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/slug-availability?slug={Uri.EscapeDataString(slug)}", Ct);
            return (body.GetProperty("available").GetBoolean(), body.GetProperty("reason").GetString());
        }

        (await Check(NewSlug())).ShouldBe((true, null));
        (await Check(taken)).ShouldBe((false, "taken"));
        (await Check("www")).ShouldBe((false, "reserved"));
        (await Check("Iron Peak")).ShouldBe((false, "invalid"));
        (await fixture.Api.ClientFor(null).GetAsync(new Uri("/api/v1/gyms/slug-availability?slug=abc", UriKind.Relative), Ct))
            .StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task The_owner_edits_the_details_but_never_the_address()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var owner = await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"]);
        var client = fixture.Api.ClientFor(owner.UserId);

        var response = await client.PatchAsJsonAsync($"/api/v1/gyms/{gym}",
            new { name = "Renamed", tagline = "New tagline", defaultTimeZone = "Europe/Belgrade", defaultLanguage = "en", slug = "hijack" }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var details = await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}", Ct);
        details.GetProperty("name").GetString().ShouldBe("Renamed");
        details.GetProperty("defaultTimeZone").GetString().ShouldBe("Europe/Belgrade");
        details.GetProperty("defaultLanguage").GetString().ShouldBe("en");
        details.GetProperty("slug").GetString().ShouldBe($"test-{gym:N}", "the address never changes (printed QR posters)");

        // An empty tagline removes it; fields not sent stay as they are.
        await client.PatchAsJsonAsync($"/api/v1/gyms/{gym}", new { tagline = "" }, Ct);
        var cleared = await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}", Ct);
        cleared.GetProperty("tagline").ValueKind.ShouldBe(JsonValueKind.Null);
        cleared.GetProperty("name").GetString().ShouldBe("Renamed");
        var detailEntries = await AuditTrail.OfAsync(Admin, gym, AuditActions.GymDetailsChanged);
        detailEntries.Count.ShouldBe(2);
        detailEntries[0].After!.Value.GetProperty("timeZone").GetString().ShouldBe("Europe/Belgrade");
    }

    [Theory]
    [InlineData("Manager", HttpStatusCode.OK, HttpStatusCode.Forbidden)]
    [InlineData("Trainer", HttpStatusCode.OK, HttpStatusCode.Forbidden)]
    [InlineData("Member", HttpStatusCode.Forbidden, HttpStatusCode.Forbidden)]
    public async Task Staff_read_the_details_and_only_the_owner_edits_them(string role, HttpStatusCode read, HttpStatusCode write)
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var person = await TestData.AddPersonAsync(Admin, gym, roles: [role]);
        var client = fixture.Api.ClientFor(person.UserId);

        (await client.GetAsync(new Uri($"/api/v1/gyms/{gym}", UriKind.Relative), Ct)).StatusCode.ShouldBe(read);
        (await client.PatchAsJsonAsync($"/api/v1/gyms/{gym}", new { name = "Mine now" }, Ct)).StatusCode.ShouldBe(write);
    }

    [Fact]
    public async Task Settings_are_saved_with_the_current_etag()
    {
        var gym = await TestData.CreateGymAsync(Admin); // created by SQL: no settings row yet
        var manager = await TestData.AddPersonAsync(Admin, gym, roles: ["Manager"]);
        var client = fixture.Api.ClientFor(manager.UserId);

        var read = await client.GetAsync(new Uri($"/api/v1/gyms/{gym}/settings", UriKind.Relative), Ct);
        read.Headers.ETag!.Tag.ShouldBe("\"0\"", "defaults, not saved yet");
        var body = await read.Content.ReadFromJsonAsync<JsonElement>(Ct);
        body.GetProperty("version").GetUInt32().ShouldBe(0u, "the version is in the body too, for clients that can't read headers");
        var values = body.GetProperty("settings").Deserialize<Dictionary<string, JsonElement>>()!;
        values["paymentGracePeriodDays"].GetInt32().ShouldBe(3);

        values["paymentGracePeriodDays"] = JsonSerializer.SerializeToElement(5);
        var saved = await PutSettingsAsync(client, gym, values, "\"0\"");
        saved.StatusCode.ShouldBe(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(Ct));
        var savedBody = await saved.Content.ReadFromJsonAsync<JsonElement>(Ct);
        savedBody.GetProperty("settings").GetProperty("paymentGracePeriodDays").GetInt32().ShouldBe(5);
        $"\"{savedBody.GetProperty("version").GetUInt32()}\"".ShouldBe(saved.Headers.ETag!.Tag);
        var settingsEntry = await AuditTrail.SingleAsync(Admin, gym, AuditActions.GymSettingsChanged);
        settingsEntry.Before!.Value.GetProperty("paymentGracePeriodDays").GetInt32().ShouldBe(3);
        settingsEntry.After!.Value.GetProperty("paymentGracePeriodDays").GetInt32().ShouldBe(5);

        (await PutSettingsAsync(client, gym, values, "\"0\"")).ShouldBeProblem(HttpStatusCode.PreconditionFailed, "common.precondition_failed");
        (await PutSettingsAsync(client, gym, values, ifMatch: null)).ShouldBeProblem(HttpStatusCode.PreconditionRequired, "common.precondition_required");
        (await PutSettingsAsync(client, gym, values, saved.Headers.ETag!.Tag)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Settings_outside_sensible_ranges_are_refused()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var owner = await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"]);
        var client = fixture.Api.ClientFor(owner.UserId);
        var values = (await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/settings", Ct))
            .GetProperty("settings").Deserialize<Dictionary<string, JsonElement>>()!;
        values["autoCheckoutMinutes"] = JsonSerializer.SerializeToElement(5);

        var response = await PutSettingsAsync(client, gym, values, "\"0\"");

        response.ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");
        (await response.Content.ReadAsStringAsync(Ct)).ShouldContain("tenancy.setting_invalid");
    }

    [Theory]
    [InlineData("FrontDesk")]
    [InlineData("Trainer")]
    [InlineData("Member")]
    public async Task Only_owners_and_managers_see_the_settings(string role)
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var person = await TestData.AddPersonAsync(Admin, gym, roles: [role]);

        (await fixture.Api.ClientFor(person.UserId).GetAsync(new Uri($"/api/v1/gyms/{gym}/settings", UriKind.Relative), Ct))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task The_checklist_follows_what_the_gym_has_set_up()
    {
        var client = fixture.Api.ClientFor(Guid.CreateVersion7());
        var created = await client.PostAsJsonAsync("/api/v1/gyms", NewGym(NewSlug()), Ct);
        var gymId = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        var before = await StepsAsync(client, gymId);
        before.ShouldBe(new Dictionary<string, string>
        {
            ["details"] = "Done", ["branding"] = "Todo", ["location"] = "Todo",
            ["catalog"] = "Todo", ["payments"] = "Todo", ["waiver"] = "Todo", ["staff"] = "Todo",
        });

        var branding = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/gyms/{gymId}/branding")
        {
            Content = JsonContent.Create(new { primaryColor = "#B91C1C", secondaryColor = "#1F2937", accentColor = "#F59E0B", fontFamily = "Inter" }),
        };
        branding.Headers.IfMatch.Add(new EntityTagHeaderValue("\"0\""));
        (await client.SendAsync(branding, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.PostAsJsonAsync($"/api/v1/gyms/{gymId}/locations", new { name = "Main", timeZone = "Europe/Skopje" }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.Created);

        var after = await StepsAsync(client, gymId);
        after["branding"].ShouldBe("Done");
        after["location"].ShouldBe("Done");
        (await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gymId}/onboarding", Ct)).GetProperty("completed").GetBoolean()
            .ShouldBeFalse("staff still to do");

        // A solo gym: "no staff to invite"; and the starter template gives it offers.
        (await client.PostAsync(new Uri($"/api/v1/gyms/{gymId}/onboarding/staff/skip", UriKind.Relative), null, Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await client.PostAsync(new Uri($"/api/v1/gyms/{gymId}/catalog/starter-template", UriKind.Relative), null, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        await client.PutAsJsonAsync($"/api/v1/gyms/{gymId}/waiver/draft", new { title = "Waiver", body = "Train safely.", requiresResign = false }, Ct);
        (await client.PostAsync(new Uri($"/api/v1/gyms/{gymId}/waiver/draft/publish", UriKind.Relative), null, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gymId}/onboarding", Ct)).GetProperty("completed").GetBoolean()
            .ShouldBeFalse("payments still to do");

        // Cash and bank transfer only (no Stripe account): the last step.
        (await client.PostAsync(new Uri($"/api/v1/gyms/{gymId}/onboarding/payments/manual-only", UriKind.Relative), null, Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gymId}/onboarding", Ct)).GetProperty("completed").GetBoolean()
            .ShouldBeTrue("every step is done");
    }

    [Fact]
    public async Task Only_the_owner_sees_the_checklist()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var manager = await TestData.AddPersonAsync(Admin, gym, roles: ["Manager"]);

        (await fixture.Api.ClientFor(manager.UserId).GetAsync(new Uri($"/api/v1/gyms/{gym}/onboarding", UriKind.Relative), Ct))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    private async Task<Dictionary<string, string>> StepsAsync(HttpClient client, Guid gymId)
    {
        var body = await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gymId}/onboarding", Ct);
        return body.GetProperty("steps").EnumerateArray()
            .ToDictionary(s => s.GetProperty("key").GetString()!, s => s.GetProperty("status").GetString()!);
    }

    private Task<HttpResponseMessage> PutSettingsAsync(HttpClient client, Guid gym, object values, string? ifMatch)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/gyms/{gym}/settings") { Content = JsonContent.Create(values) };
        if (ifMatch is not null)
        {
            request.Headers.IfMatch.Add(new EntityTagHeaderValue(ifMatch));
        }

        return client.SendAsync(request, Ct);
    }
}
