using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace LiftArena.IntegrationTests;

/// <summary>#23: branding with ETag / If-Match, permissions, validation, and the theme on the public gym page.</summary>
public class BrandingTests(DatabaseFixture fixture)
{
    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly object IronPeak = new { primaryColor = "#b91c1c", secondaryColor = "#1F2937", accentColor = "#F59E0B", fontFamily = "Montserrat" };

    [Fact]
    public async Task A_gym_without_branding_shows_the_neutral_brand_at_version_0()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var trainer = await TestData.AddPersonAsync(Admin, gym, roles: ["Trainer"]);

        var response = await fixture.Api.ClientFor(trainer.UserId).GetAsync(new Uri($"/api/v1/gyms/{gym}/branding", UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.ETag?.Tag.ShouldBe("\"0\"");
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("primaryColor").GetString().ShouldBe("#4F46E5");
    }

    [Fact]
    public async Task Saving_needs_the_current_etag_so_nobody_overwrites_someone_else()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var owner = await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"]);
        var client = fixture.Api.ClientFor(owner.UserId);

        (await PutAsync(client, gym, IronPeak, ifMatch: null)).ShouldBeProblem(HttpStatusCode.PreconditionRequired, "common.precondition_required");

        var first = await PutAsync(client, gym, IronPeak, ifMatch: "\"0\"");
        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        var saved = await first.Content.ReadFromJsonAsync<JsonElement>(Ct);
        saved.GetProperty("primaryColor").GetString().ShouldBe("#B91C1C", "stored in one spelling");
        var etag = first.Headers.ETag!.Tag;
        etag.ShouldNotBe("\"0\"");

        // A second tab still holding version 0 tries to save: refused, the first change survives.
        (await PutAsync(client, gym, new { primaryColor = "#000000", secondaryColor = "#000000", accentColor = "#000000", fontFamily = "Inter" }, "\"0\""))
            .ShouldBeProblem(HttpStatusCode.PreconditionFailed, "common.precondition_failed");

        var second = await PutAsync(client, gym, new { primaryColor = "#0F766E", secondaryColor = "#334155", accentColor = "#F472B6", fontFamily = "Manrope" }, etag);
        second.StatusCode.ShouldBe(HttpStatusCode.OK);
        second.Headers.ETag!.Tag.ShouldNotBe(etag, "every save changes the version (the phone's theme cache relies on it)");
    }

    [Theory]
    [InlineData("Manager", HttpStatusCode.OK, HttpStatusCode.Forbidden)]
    [InlineData("FrontDesk", HttpStatusCode.OK, HttpStatusCode.Forbidden)]
    [InlineData("Member", HttpStatusCode.Forbidden, HttpStatusCode.Forbidden)]
    public async Task Only_the_owner_changes_branding(string role, HttpStatusCode read, HttpStatusCode write)
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var person = await TestData.AddPersonAsync(Admin, gym, roles: [role]);
        var client = fixture.Api.ClientFor(person.UserId);

        (await client.GetAsync(new Uri($"/api/v1/gyms/{gym}/branding", UriKind.Relative), Ct)).StatusCode.ShouldBe(read);
        (await PutAsync(client, gym, IronPeak, "\"0\"")).StatusCode.ShouldBe(write);
    }

    [Fact]
    public async Task Colors_and_fonts_outside_the_presets_are_refused()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var owner = await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"]);

        var response = await PutAsync(fixture.Api.ClientFor(owner.UserId), gym,
            new { primaryColor = "red", secondaryColor = "#1F2937", accentColor = "#F59E0B", fontFamily = "Comic Sans MS" }, "\"0\"");

        response.ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");
        var body = await response.Content.ReadAsStringAsync(Ct);
        body.ShouldContain("tenancy.color_invalid");
        body.ShouldContain("tenancy.font_invalid");
    }

    [Fact]
    public async Task The_public_gym_page_carries_the_theme_and_its_version()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var owner = await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"]);
        var saved = await PutAsync(fixture.Api.ClientFor(owner.UserId), gym, IronPeak, "\"0\"");
        var version = (await saved.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("version").GetUInt32();

        var page = await fixture.Api.CreateClient().GetFromJsonAsync<JsonElement>($"/api/v1/public/gyms/test-{gym:N}", Ct);

        var branding = page.GetProperty("branding");
        branding.GetProperty("fontFamily").GetString().ShouldBe("Montserrat");
        branding.GetProperty("version").GetUInt32().ShouldBe(version);
    }

    private Task<HttpResponseMessage> PutAsync(HttpClient client, Guid gym, object body, string? ifMatch)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/gyms/{gym}/branding") { Content = JsonContent.Create(body) };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return client.SendAsync(request, Ct);
    }
}
