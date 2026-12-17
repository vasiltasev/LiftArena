using LiftArena.Notifications.Contracts;
using LiftArena.Notifications.Email.Sending;
using LiftArena.Scheduling.Contracts;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.IntegrationTests;

/// <summary>#166: notifications that go by email are sent once, branded, in the person's text; failures retry later.</summary>
public sealed class NotificationEmailTests(DatabaseFixture fixture) : IAsyncLifetime
{
    private readonly CapturingSender _emails = new();
    private readonly CheckInWorld _world = new(fixture);
    private WebApplicationFactory<Program> _api = null!;

    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _api = fixture.Api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(_emails);
            services.AddTransient<IEmailSender>(sp => sp.GetRequiredService<CapturingSender>());
        }));
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => _api.DisposeAsync();

    private async Task BlockAsync(Guid gym, Guid member)
    {
        using var scope = _api.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gym);
        foreach (var handler in scope.ServiceProvider.GetServices<IDomainEventHandler<MemberBlockedFromBooking>>())
        {
            await handler.HandleAsync(new MemberBlockedFromBooking(Guid.CreateVersion7(), member, DateTimeOffset.UtcNow.AddDays(7), 3, DateTimeOffset.UtcNow), Ct);
        }
    }

    private async Task<int> SendDueAsync()
    {
        using var scope = _api.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<INotificationsApi>().SendDueAsync(Ct);
    }

    [Fact]
    public async Task A_booking_block_is_emailed_once_and_a_failure_waits_for_a_retry()
    {
        var desk = await _world.DeskAsync(Ct);
        await BlockAsync(desk.Gym, desk.MemberGymUserId);

        (await SendDueAsync()).ShouldBeGreaterThanOrEqualTo(1);
        await SendDueAsync(); // nothing left for this person
        // Only this member's: other tests running at the same time may have block emails pending, which the run above sends too.
        var address = await TestData.ScalarAsync<string>(Admin, "SELECT email FROM identity.users WHERE id = $1", desk.MemberUserId);
        var mine = _emails.Sent.Where(e => e.To == address && e.Subject.StartsWith("Booking paused until", StringComparison.Ordinal)).ToList();
        mine.Count.ShouldBe(1, "sent once");
        mine[0].Html.ShouldNotContain("Manage notifications", customMessage: "a booking block can't be turned off");
        (await TestData.ScalarAsync<string>(Admin,
            "SELECT d.status FROM notifications.notification_deliveries d JOIN notifications.notifications n ON n.id = d.notification_id WHERE n.user_id = $1 AND d.channel = 'Email'", desk.MemberUserId))
            .ShouldBe("Sent");

        // The provider fails: the delivery stays pending with a later attempt, and the next run (too early) sends nothing.
        var other = await _world.DeskAsync(Ct);
        await BlockAsync(other.Gym, other.MemberGymUserId);
        _emails.FailuresLeft = 1;
        await SendDueAsync();
        _emails.FailuresLeft = 0;
        var state = await TestData.ScalarAsync<string>(Admin,
            "SELECT d.status || ':' || d.attempts || ':' || (d.next_attempt_at > now()) FROM notifications.notification_deliveries d JOIN notifications.notifications n ON n.id = d.notification_id WHERE n.user_id = $1 AND d.channel = 'Email'", other.MemberUserId);
        state.ShouldBe("Pending:1:true");
    }
}
