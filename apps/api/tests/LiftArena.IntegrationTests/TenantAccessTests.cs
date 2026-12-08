using System.Net;
using System.Net.Http.Json;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.IntegrationTests;

/// <summary>
/// #77: only active people get into a gym, a gym that is suspended, cancelled or past its trial is read-only, and
/// changes made through Tenancy apply to the next request despite the access cache.
/// </summary>
public class TenantAccessTests(DatabaseFixture fixture)
{
    private static readonly object NewLocation = new { name = "Centar", timeZone = "Europe/Skopje", maxCapacity = 80 };

    private string Admin => fixture.AdminConnectionString;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_suspended_person_is_refused_with_a_code_the_app_can_explain()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var owner = await TestData.AddPersonAsync(Admin, gym, status: "Suspended", roles: ["Owner"]);
        using var client = fixture.Api.ClientFor(owner.UserId);

        (await client.GetAsync($"/api/v1/gyms/{gym}/me", Ct)).ShouldBeProblem(HttpStatusCode.Forbidden, "tenancy.membership_suspended");
        (await client.PostAsJsonAsync($"/api/v1/gyms/{gym}/locations", NewLocation, Ct))
            .ShouldBeProblem(HttpStatusCode.Forbidden, "tenancy.membership_suspended");
    }

    [Theory]
    [InlineData("Suspended", null)]
    [InlineData("Cancelled", null)]
    [InlineData("Trial", -1)]
    public async Task A_gym_that_is_not_operating_is_read_only(string status, int? trialEndsInDays)
    {
        var gym = await TestData.CreateGymAsync(Admin);
        await TestData.ExecuteAsync(
            Admin,
            "UPDATE tenancy.gyms SET status = $2, trial_ends_at = now() + make_interval(days => $3) WHERE id = $1",
            gym, status, trialEndsInDays ?? 0);
        var owner = await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"]);
        using var client = fixture.Api.ClientFor(owner.UserId);

        var access = await client.GetFromJsonAsync<AccessDto>($"/api/v1/gyms/{gym}/me", Ct);
        access!.GymReadOnly.ShouldBeTrue();
        (await client.GetAsync($"/api/v1/gyms/{gym}/locations", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await client.PostAsJsonAsync($"/api/v1/gyms/{gym}/locations", NewLocation, Ct))
            .ShouldBeProblem(HttpStatusCode.Forbidden, "tenancy.gym_read_only");
    }

    [Theory]
    [InlineData("Active", null)]
    [InlineData("PastDue", null)]
    [InlineData("Trial", 3)]
    public async Task An_operating_gym_accepts_changes(string status, int? trialEndsInDays)
    {
        var gym = await TestData.CreateGymAsync(Admin);
        await TestData.ExecuteAsync(
            Admin,
            "UPDATE tenancy.gyms SET status = $2, trial_ends_at = now() + make_interval(days => $3) WHERE id = $1",
            gym, status, trialEndsInDays ?? 0);
        var owner = await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"]);
        using var client = fixture.Api.ClientFor(owner.UserId);

        (await client.GetFromJsonAsync<AccessDto>($"/api/v1/gyms/{gym}/me", Ct))!.GymReadOnly.ShouldBeFalse();
        (await client.PostAsJsonAsync($"/api/v1/gyms/{gym}/locations", NewLocation, Ct)).StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Suspending_someone_through_Tenancy_applies_to_their_next_request_despite_the_cache()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var member = await TestData.AddPersonAsync(Admin, gym, roles: ["Member"]);
        using var client = fixture.Api.ClientFor(member.UserId);
        (await client.GetAsync($"/api/v1/gyms/{gym}/me", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK); // now cached

        await ChangeGymUserAsync(gym, member.GymUserId, g => g.Suspend());
        (await client.GetAsync($"/api/v1/gyms/{gym}/me", Ct)).ShouldBeProblem(HttpStatusCode.Forbidden, "tenancy.membership_suspended");

        await ChangeGymUserAsync(gym, member.GymUserId, g => g.Reinstate());
        (await client.GetAsync($"/api/v1/gyms/{gym}/me", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    /// <summary>A change saved through Tenancy's own DbContext, as a future "suspend member" endpoint will do.</summary>
    private async Task ChangeGymUserAsync(Guid gymId, Guid gymUserId, Action<LiftArena.Tenancy.Domain.GymUser> change)
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gymId);
        var db = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
        var gymUser = await db.GymUsers.SingleAsync(g => g.Id == gymUserId, Ct);
        change(gymUser);
        await db.SaveChangesAsync(Ct);
    }

    private sealed record AccessDto(Guid GymId, bool GymReadOnly);
}
