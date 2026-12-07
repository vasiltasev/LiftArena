using System.Net;
using System.Net.Http.Json;

namespace LiftArena.IntegrationTests;

/// <summary>The whole stack: HTTP → validation → handler → EF Core → PostgreSQL → ProblemDetails.</summary>
public class PublicGymEndpointTests(DatabaseFixture fixture)
{
    private readonly HttpClient _client = fixture.Api.CreateClient();

    [Fact]
    public async Task Seeded_gym_is_returned_from_the_database()
    {
        var gym = await _client.GetFromJsonAsync<GymDto>("/api/v1/public/gyms/iron-peak", TestContext.Current.CancellationToken);

        gym.ShouldNotBeNull();
        gym.Name.ShouldBe("Iron Peak");
        gym.Status.ShouldBe("Active");
    }

    [Fact]
    public async Task Unknown_gym_is_404_with_an_error_code()
    {
        var response = await _client.GetAsync(new Uri("/api/v1/public/gyms/no-such-gym", UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("tenancy.gym_not_found");
    }

    [Fact]
    public async Task Readiness_includes_the_database()
    {
        var response = await _client.GetAsync(new Uri("/health/ready", UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    private sealed record GymDto(Guid Id, string Slug, string Name, string? Tagline, string Status);
}
