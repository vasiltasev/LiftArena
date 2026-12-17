using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LiftArena.Billing.Contracts;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.IntegrationTests;

/// <summary>#167: desk plans ending soon are announced once, owners hear about a failed LiftArena payment, members about theirs.</summary>
public sealed class NoticeTests(DatabaseFixture fixture)
{
    private readonly CheckInWorld _world = new(fixture);

    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_desk_plan_ending_in_two_days_is_announced_once()
    {
        var desk = await _world.DeskAsync(Ct);
        await _world.SellAsync(desk, desk.Monthly, Ct);
        await TestData.ExecuteAsync(Admin, "UPDATE billing.member_plans SET current_period_end = now() + interval '2 days' WHERE gym_user_id = $1", desk.MemberGymUserId);

        var billing = fixture.Api.Services.CreateScope().ServiceProvider.GetRequiredService<IBillingApi>();
        await billing.RunDailyNoticesAsync(Ct);
        await billing.RunDailyNoticesAsync(Ct);

        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM billing.outbox_messages WHERE type = 'billing.membership_expiring_soon' AND tenant_gym_id = $1", desk.Gym)).ShouldBe(1);
    }

    [Fact]
    public async Task Owners_hear_when_the_gyms_LiftArena_payment_fails_and_members_when_theirs_does()
    {
        var desk = await _world.DeskAsync(Ct);
        await TestData.ExecuteAsync(Admin, "UPDATE tenancy.gyms SET status = 'Active' WHERE id = $1", desk.Gym);
        var ownerUser = await _world.AccountAsync(Ct);
        await TestData.AddUserToGymAsync(Admin, desk.Gym, ownerUser, "Active", null, "Owner");

        var tenancy = fixture.Api.Services.CreateScope().ServiceProvider.GetRequiredService<ITenancyApi>();
        await tenancy.SetPlatformStatusAsync(desk.Gym, PlatformStatus.PastDue, null, Ct);
        await tenancy.SetPlatformStatusAsync(desk.Gym, PlatformStatus.PastDue, null, Ct); // Stripe tells again: no second notice
        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM tenancy.outbox_messages WHERE type = 'tenancy.platform_payment_failed' AND tenant_gym_id = $1", desk.Gym)).ShouldBe(1);

        using var scope = fixture.Api.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(desk.Gym);
        foreach (var handler in scope.ServiceProvider.GetServices<IDomainEventHandler<PlatformPaymentFailed>>())
        {
            await handler.HandleAsync(new PlatformPaymentFailed(desk.Gym, DateTimeOffset.UtcNow), Ct);
        }

        foreach (var handler in scope.ServiceProvider.GetServices<IDomainEventHandler<MemberPaymentFailed>>())
        {
            await handler.HandleAsync(new MemberPaymentFailed(Guid.CreateVersion7(), desk.MemberGymUserId, "Monthly with trainer", DateTimeOffset.UtcNow), Ct);
        }

        var owner = (await _world.Client(ownerUser).GetFromJsonAsync<JsonElement>("/api/v1/me/notifications", Ct)).GetProperty("items");
        owner.EnumerateArray().Single().GetProperty("type").GetString().ShouldBe("platform_payment_failed");
        (await TestData.ScalarAsync<string>(Admin,
            "SELECT string_agg(d.channel, ',') FROM notifications.notification_deliveries d JOIN notifications.notifications n ON n.id = d.notification_id WHERE n.user_id = $1", ownerUser))
            .ShouldBe("Email", "a gym account notice goes by email");
        var member = (await _world.Client(desk.MemberUserId).GetFromJsonAsync<JsonElement>("/api/v1/me/notifications", Ct)).GetProperty("items")[0];
        member.GetProperty("title").GetString().ShouldBe("Payment failed: Monthly with trainer");
    }
}
