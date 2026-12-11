using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace LiftArena.IntegrationTests;

/// <summary>Review item 5: behind Azure's ingress the per-IP rate limits must count each client, not the proxy.</summary>
public sealed class ProxyHeadersTests(DatabaseFixture fixture)
{
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task With_the_proxy_switched_on_each_client_IP_gets_its_own_limit_and_only_the_proxys_entry_counts()
    {
        await using var api = Api(proxy: true);

        (await LoginAsync(api, "203.0.113.10")).StatusCode.ShouldNotBe(HttpStatusCode.TooManyRequests);
        (await LoginAsync(api, "203.0.113.10")).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests, "same client, limit 1");
        (await LoginAsync(api, "203.0.113.20")).StatusCode.ShouldNotBe(HttpStatusCode.TooManyRequests, "another client behind the same proxy");

        // A client can't pick its IP: what it sends sits left of the entry the proxy appends, and only that one counts.
        (await LoginAsync(api, "198.51.100.1, 203.0.113.20")).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Without_a_proxy_the_header_is_ignored()
    {
        await using var api = Api(proxy: false);

        await LoginAsync(api, "203.0.113.10");
        (await LoginAsync(api, "203.0.113.20")).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests, "a made-up header doesn't give a new limit");
    }

    private WebApplicationFactory<Program> Api(bool proxy) => fixture.Api.WithWebHostBuilder(builder =>
    {
        builder.UseSetting("ProxyHeaders:Enabled", proxy ? "true" : "false");
        builder.UseSetting("RateLimits:auth-login:PermitLimit", "1");
    });

    private Task<HttpResponseMessage> LoginAsync(WebApplicationFactory<Program> api, string forwardedFor)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = JsonContent.Create(new { email = "nobody@example.com", password = "wrong password", deviceName = "test" }),
        };
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        return api.CreateClient().SendAsync(request, Ct);
    }
}
