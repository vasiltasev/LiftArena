using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace LiftArena.IntegrationTests;

/// <summary>#207: "Log in as …" for visitors, off unless Demo:Enabled, and what demo accounts may not do.</summary>
public sealed class DemoLoginTests(DatabaseFixture fixture)
{
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    private WebApplicationFactory<Program> Demo(int? permits = null) => fixture.Api.WithWebHostBuilder(b =>
    {
        b.UseSetting("Demo:Enabled", "true");
        if (permits is { } p)
        {
            b.UseSetting("RateLimits:auth-demo:PermitLimit", p.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    });

    [Fact]
    public async Task The_demo_is_off_unless_switched_on()
    {
        // Off in code unless Demo:Enabled; Development turns it on for local use, so the test switches it off.
        await using var off = fixture.Api.WithWebHostBuilder(b => b.UseSetting("Demo:Enabled", "false"));
        using var client = off.CreateClient();
        var info = await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/demo", Ct);
        info.GetProperty("enabled").GetBoolean().ShouldBeFalse();
        info.GetProperty("roles").GetArrayLength().ShouldBe(0);
        (await client.PostAsJsonAsync("/api/v1/auth/demo", new { role = "Owner" }, Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "identity.demo_unavailable");
    }

    [Fact]
    public async Task A_visitor_signs_in_by_role_and_the_shared_account_cannot_be_taken_over_or_used_outside_the_demo()
    {
        await using var demo = Demo();
        using var client = demo.CreateClient();
        var info = await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/demo", Ct);
        info.GetProperty("roles").EnumerateArray().Select(r => r.GetString()).ShouldBe(["Owner", "FrontDesk", "Trainer", "Member"]);
        (await client.PostAsJsonAsync("/api/v1/auth/demo", new { role = "PlatformAdmin" }, Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "identity.demo_unavailable");

        var signedIn = await client.PostAsJsonAsync("/api/v1/auth/demo", new { role = "Owner", deviceName = "Demo test" }, Ct);
        signedIn.StatusCode.ShouldBe(HttpStatusCode.OK);
        var tokens = await signedIn.Content.ReadFromJsonAsync<JsonElement>(Ct);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.GetProperty("accessToken").GetString());

        var me = await client.GetFromJsonAsync<JsonElement>("/api/v1/me", Ct);
        me.GetProperty("email").GetString().ShouldBe("owner@ironpeak.local");
        me.GetProperty("isDemo").GetBoolean().ShouldBeTrue();
        (await client.GetAsync(new Uri("/api/v1/me/gyms", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.OK, "the app works normally");

        (await client.PatchAsJsonAsync("/api/v1/me", new { firstName = "Hacked" }, Ct)).ShouldBeProblem(HttpStatusCode.Forbidden, "common.demo_not_allowed");
        (await client.PostAsJsonAsync("/api/v1/me/change-password", new { currentPassword = "LiftArena-demo-1", newPassword = "something-else-123" }, Ct))
            .ShouldBeProblem(HttpStatusCode.Forbidden, "common.demo_not_allowed");
        using (var delete = new HttpRequestMessage(HttpMethod.Delete, "/api/v1/me") { Content = JsonContent.Create(new { password = "LiftArena-demo-1" }) })
        {
            (await client.SendAsync(delete, Ct)).ShouldBeProblem(HttpStatusCode.Forbidden, "common.demo_not_allowed");
        }

        (await client.PostAsync(new Uri("/api/v1/auth/logout-all", UriKind.Relative), null, Ct)).ShouldBeProblem(HttpStatusCode.Forbidden, "common.demo_not_allowed");
        (await client.GetAsync(new Uri("/api/v1/me/sessions", UriKind.Relative), Ct)).ShouldBeProblem(HttpStatusCode.Forbidden, "common.demo_not_allowed");
        (await client.PostAsJsonAsync("/api/v1/gyms", new { name = "Spam gym", slug = "spam-gym", timeZone = "Europe/Skopje", defaultLanguage = "en" }, Ct))
            .ShouldBeProblem(HttpStatusCode.Forbidden, "common.demo_not_allowed");
        (await client.PostAsJsonAsync("/api/v1/me/photo/upload-url", new { contentType = "image/png" }, Ct)).ShouldBeProblem(HttpStatusCode.Forbidden, "common.demo_not_allowed");
    }

    [Fact]
    public async Task Demo_logins_are_rate_limited_per_client()
    {
        await using var demo = Demo(permits: 2);
        using var client = demo.CreateClient();
        for (var i = 0; i < 2; i++)
        {
            (await client.PostAsJsonAsync("/api/v1/auth/demo", new { role = "Owner" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        (await client.PostAsJsonAsync("/api/v1/auth/demo", new { role = "Owner" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }
}
