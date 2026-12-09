using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LiftArena.Billing.Domain;
using LiftArena.Billing.Persistence;
using LiftArena.CheckIn.Domain;
using LiftArena.Identity.Contracts;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace LiftArena.IntegrationTests;

/// <summary>A gym ready for check-in tests (#41–#43): a location, a front desk person there, a member, offers, real codes.</summary>
internal sealed class CheckInWorld(DatabaseFixture fixture)
{
    private string Admin => fixture.AdminConnectionString;

    public static long Now => QrCodes.WindowAt(DateTimeOffset.UtcNow);

    public sealed record Desk(Guid Gym, Guid Location, Guid DeskUserId, Guid DeskGymUserId, Guid MemberUserId, Guid MemberGymUserId, Guid Monthly, Guid DayPass);

    public async Task<Desk> DeskAsync(CancellationToken ct)
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var location = Guid.CreateVersion7();
        await TestData.ExecuteAsync(Admin,
            "INSERT INTO tenancy.locations (id, gym_id, name, time_zone, is_active, created_at, updated_at) VALUES ($1, $2, 'Centar', 'Europe/Skopje', true, now(), now())", location, gym);
        var desk = await TestData.AddPersonAsync(Admin, gym, roles: ["FrontDesk"]);
        await TestData.AssignLocationAsync(Admin, gym, desk.GymUserId, location);
        var memberUserId = await AccountAsync(ct);
        var memberGymUserId = await TestData.AddUserToGymAsync(Admin, gym, memberUserId, "Active", null, "Member");

        await using var scope = fixture.Api.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gym);
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
        var access = Service.Create(gym, "Gym access", ServiceKind.Access, null, false, null, false);
        PlanDetails Offer(string name, BillingType type, int? days) => new(
            name, null, new Money(100_00, "MKD"), type, type == BillingType.Recurring ? BillingInterval.Month : null, days,
            LocationAccess.AllLocations, [], 0, 0, new Money(0, "MKD"), [new EntitlementDetails(access.Id, AllowanceType.Unlimited, null, null)]);
        var monthly = Plan.Create(gym, Offer("Monthly", BillingType.Recurring, null));
        var dayPass = Plan.Create(gym, Offer("Day pass", BillingType.OneTime, 1));
        db.AddRange(access, monthly, dayPass);
        await db.SaveChangesAsync(ct);
        return new Desk(gym, location, desk.UserId, desk.GymUserId, memberUserId, memberGymUserId, monthly.Id, dayPass.Id);
    }

    public async Task<Guid> AccountAsync(CancellationToken ct)
    {
        var identity = fixture.Api.Services.CreateScope().ServiceProvider.GetRequiredService<IIdentityApi>();
        return (await identity.CreateConfirmedAccountAsync(new NewAccount(
            $"scan-{Guid.NewGuid():N}@example.com", "correct horse battery", "Ana", "Petrovska", "+38970123456", new DateOnly(1995, 4, 12), "Female", "en", "Marko", "+38970999888"), ct))!.Value;
    }

    public async Task SellAsync(Desk desk, Guid planId, CancellationToken ct)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/gyms/{desk.Gym}/members/{desk.MemberGymUserId}/plans")
        {
            Content = JsonContent.Create(new { planId, method = "Cash" }),
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        (await Client(desk.DeskUserId).SendAsync(request, ct)).StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    /// <summary>The member opens the Check-in tab once: the credential row exists from then on.</summary>
    public Task CredentialAsync(Desk desk, CancellationToken ct) => Client(desk.MemberUserId).GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{desk.Gym}/me/checkin-credential", ct);

    public string Code(Desk desk, long window, int version = 1)
    {
        var key = fixture.Api.Services.GetRequiredService<IOptions<CheckInOptions>>().Value.MasterKeyBytes;
        return QrCodes.Code(QrCodes.Secret(key, desk.MemberGymUserId, version), version, desk.MemberGymUserId, window, CodePurpose.Entry);
    }

    public HttpClient Client(Guid userId)
    {
        var client = fixture.Api.CreateClient();
        client.DefaultRequestHeaders.Add(TestLogin.Header, userId.ToString());
        return client;
    }
}
