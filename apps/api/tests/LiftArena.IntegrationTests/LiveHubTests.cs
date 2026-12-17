using System.Collections.Concurrent;
using LiftArena.CheckIn.Contracts;
using LiftArena.Scheduling.Contracts;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.IntegrationTests;

/// <summary>#169: the live hub checks every join on the server and delivers hints after the change is saved.</summary>
public sealed class LiveHubTests(DatabaseFixture fixture)
{
    private readonly CheckInWorld _world = new(fixture);

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(HubConnection Hub, ConcurrentQueue<string> Got)> ConnectAsync(Guid userId)
    {
        var got = new ConcurrentQueue<string>();
        var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(fixture.Api.Server.BaseAddress, "/hubs/live"), options =>
            {
                options.HttpMessageHandlerFactory = _ => fixture.Api.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling; // the test server has no WebSockets
                options.Headers.Add(TestLogin.Header, userId.ToString());
            })
            .Build();
        foreach (var name in new[] { "CheckInRecorded", "OccupancyChanged", "SpotsChanged", "BookingUpdated", "NotificationCreated", "MessageReceived" })
        {
            hub.On<object>(name, _ => got.Enqueue(name));
        }

        await hub.StartAsync(Ct);
        return (hub, got);
    }

    private async Task DeliverAsync<TEvent>(Guid gym, TEvent domainEvent)
        where TEvent : LiftArena.SharedKernel.Domain.IDomainEvent
    {
        using var scope = fixture.Api.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gym);
        foreach (var handler in scope.ServiceProvider.GetServices<IDomainEventHandler<TEvent>>())
        {
            await handler.HandleAsync(domainEvent, Ct);
        }
    }

    private static async Task<bool> ArrivesAsync(ConcurrentQueue<string> got, string name)
    {
        for (var i = 0; i < 50 && !got.Contains(name); i++)
        {
            await Task.Delay(100);
        }

        return got.Contains(name);
    }

    [Fact]
    public async Task Joins_are_checked_and_hints_reach_the_right_screens()
    {
        var desk = await _world.DeskAsync(Ct);
        var other = await _world.DeskAsync(Ct); // another gym
        var (member, memberGot) = await ConnectAsync(desk.MemberUserId);
        var (staff, staffGot) = await ConnectAsync(desk.DeskUserId);
        var (outsider, _) = await ConnectAsync(other.MemberUserId);

        (await member.InvokeAsync<bool>("WatchFrontDesk", desk.Gym, desk.Location, Ct)).ShouldBeFalse("members don't see the desk feed");
        (await member.InvokeAsync<bool>("WatchOccupancy", desk.Gym, desk.Location, Ct)).ShouldBeTrue("the gym shows occupancy (default)");
        (await staff.InvokeAsync<bool>("WatchFrontDesk", desk.Gym, desk.Location, Ct)).ShouldBeTrue();
        (await outsider.InvokeAsync<bool>("WatchOccupancy", desk.Gym, desk.Location, Ct)).ShouldBeFalse("another gym's member");
        (await member.InvokeAsync<bool>("WatchSession", desk.Gym, Guid.CreateVersion7(), Ct)).ShouldBeFalse("no such class here");

        await DeliverAsync(desk.Gym, new CheckedIn(Guid.CreateVersion7(), desk.Gym, desk.Location, desk.MemberGymUserId, DateTimeOffset.UtcNow));
        (await ArrivesAsync(staffGot, "CheckInRecorded")).ShouldBeTrue();
        (await ArrivesAsync(memberGot, "OccupancyChanged")).ShouldBeTrue();
        memberGot.ShouldNotContain("CheckInRecorded");

        await DeliverAsync(desk.Gym, new MemberBlockedFromBooking(Guid.CreateVersion7(), desk.MemberGymUserId, DateTimeOffset.UtcNow.AddDays(7), 3, DateTimeOffset.UtcNow));
        (await ArrivesAsync(memberGot, "NotificationCreated")).ShouldBeTrue("the bell refreshes");
        staffGot.ShouldNotContain("NotificationCreated");

        await Task.WhenAll(member.DisposeAsync().AsTask(), staff.DisposeAsync().AsTask(), outsider.DisposeAsync().AsTask());
    }

    [Fact]
    public async Task A_message_to_the_gym_reaches_the_member_and_the_desk_watching_the_inbox_but_members_cant_watch_it()
    {
        var gym = await TestData.CreateGymAsync(fixture.AdminConnectionString);
        var member = await TestData.AddPersonAsync(fixture.AdminConnectionString, gym, roles: ["Member"]);
        var desk = await TestData.AddPersonAsync(fixture.AdminConnectionString, gym, roles: ["FrontDesk"]);
        var (memberHub, memberGot) = await ConnectAsync(member.UserId);
        var (deskHub, deskGot) = await ConnectAsync(desk.UserId);
        (await memberHub.InvokeAsync<bool>("WatchInbox", gym, Ct)).ShouldBeFalse("members don't read the gym's inbox");
        (await deskHub.InvokeAsync<bool>("WatchInbox", gym, Ct)).ShouldBeTrue();

        await DeliverAsync(gym, new LiftArena.Messaging.Contracts.MessageSent(
            gym, Guid.CreateVersion7(), Guid.CreateVersion7(), member.GymUserId, null, member.GymUserId, true, "Hi", DateTimeOffset.UtcNow));

        (await ArrivesAsync(memberGot, "MessageReceived")).ShouldBeTrue();
        (await ArrivesAsync(deskGot, "MessageReceived")).ShouldBeTrue();
        await memberHub.DisposeAsync();
        await deskHub.DisposeAsync();
    }
}
