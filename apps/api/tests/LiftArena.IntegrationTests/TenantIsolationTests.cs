using System.Net;
using System.Net.Http.Json;

namespace LiftArena.IntegrationTests;

/// <summary>ADR 0002 through the whole stack: a person of Gym A can never reach Gym B, and can't tell it exists.</summary>
public class TenantIsolationTests(DatabaseFixture fixture)
{
    private string Admin => fixture.AdminConnectionString;

    [Fact]
    public async Task Member_gets_their_roles_at_their_own_gym()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var person = await TestData.AddPersonAsync(Admin, gym, roles: ["Trainer", "Member"]);

        var access = await fixture.Api.ClientFor(person.UserId)
            .GetFromJsonAsync<AccessDto>($"/api/v1/gyms/{gym}/me", TestContext.Current.CancellationToken);

        access.ShouldNotBeNull();
        access.GymId.ShouldBe(gym);
        access.GymUserId.ShouldBe(person.GymUserId);
        access.Roles.ShouldBe(["Trainer", "Member"], ignoreOrder: true);
    }

    [Fact]
    public async Task User_of_gym_A_gets_404_for_gym_B()
    {
        var gymA = await TestData.CreateGymAsync(Admin);
        var gymB = await TestData.CreateGymAsync(Admin);
        var personA = await TestData.AddPersonAsync(Admin, gymA, roles: ["Owner"]);
        await TestData.AddPersonAsync(Admin, gymB, roles: ["Owner"]);

        var response = await fixture.Api.ClientFor(personA.UserId)
            .GetAsync(new Uri($"/api/v1/gyms/{gymB}/me", UriKind.Relative), TestContext.Current.CancellationToken);

        await ShouldBeGymNotFound(response);
    }

    [Fact]
    public async Task Unknown_gym_looks_exactly_like_someone_elses_gym()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var person = await TestData.AddPersonAsync(Admin, gym, roles: ["Member"]);

        var response = await fixture.Api.ClientFor(person.UserId)
            .GetAsync(new Uri($"/api/v1/gyms/{Guid.CreateVersion7()}/me", UriKind.Relative), TestContext.Current.CancellationToken);

        await ShouldBeGymNotFound(response);
    }

    [Fact]
    public async Task Person_who_left_the_gym_loses_access()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var person = await TestData.AddPersonAsync(Admin, gym, status: "Left", roles: ["Member"]);

        var response = await fixture.Api.ClientFor(person.UserId)
            .GetAsync(new Uri($"/api/v1/gyms/{gym}/me", UriKind.Relative), TestContext.Current.CancellationToken);

        await ShouldBeGymNotFound(response);
    }

    [Fact]
    public async Task Anonymous_caller_gets_401()
    {
        var gym = await TestData.CreateGymAsync(Admin);

        var response = await fixture.Api.ClientFor(null)
            .GetAsync(new Uri($"/api/v1/gyms/{gym}/me", UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private static async Task ShouldBeGymNotFound(HttpResponseMessage response)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("tenancy.gym_not_found");
    }

    private sealed record AccessDto(Guid GymId, Guid GymUserId, string[] Roles, Guid[] LocationIds);
}
