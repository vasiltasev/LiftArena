using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LiftArena.Billing.Contracts;
using LiftArena.Identity.Contracts;
using LiftArena.Scheduling.Contracts;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.IntegrationTests;

/// <summary>#164: events become notifications for the right people, in their language, once; the inbox is private.</summary>
public sealed class NotificationTests(DatabaseFixture fixture)
{
    private readonly CheckInWorld _world = new(fixture);

    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task DeliverAsync<TEvent>(Guid gym, TEvent domainEvent)
        where TEvent : IDomainEvent
    {
        using var scope = fixture.Api.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gym);
        foreach (var handler in scope.ServiceProvider.GetServices<IDomainEventHandler<TEvent>>())
        {
            await handler.HandleAsync(domainEvent, Ct);
        }
    }

    [Fact]
    public async Task Events_notify_the_right_people_once_in_their_language_and_each_reads_only_their_own()
    {
        var desk = await _world.DeskAsync(Ct);
        var memberUser = desk.MemberUserId;
        var member = desk.MemberGymUserId;
        var markoUser = await _world.AccountAsync(Ct);
        var marko = await TestData.AddUserToGymAsync(Admin, desk.Gym, markoUser, "Active", null, "Trainer");
        var elenaUser = await _world.AccountAsync(Ct);
        var elena = await TestData.AddUserToGymAsync(Admin, desk.Gym, elenaUser, "Active", null, "Trainer");
        await TestData.ExecuteAsync(Admin, "UPDATE identity.users SET preferred_language = 'mk' WHERE id = $1", memberUser);

        // Marko turns off push for trainer changes; always-sent categories can't be changed or even listed.
        var markoClient = _world.Client(markoUser);
        var prefs = await markoClient.GetFromJsonAsync<JsonElement>("/api/v1/me/notification-preferences", Ct);
        prefs.EnumerateArray().Select(p => p.GetProperty("category").GetString()).ShouldNotContain("ClassCancelled");
        prefs.EnumerateArray().Single(p => p.GetProperty("category").GetString() == "MembershipExpiring").GetProperty("channels").GetArrayLength().ShouldBe(2);
        (await markoClient.PutAsJsonAsync("/api/v1/me/notification-preferences", new { changes = new[] { new { category = "ClassCancelled", channel = "Push", enabled = false } } }, Ct))
            .ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");
        var saved = await markoClient.PutAsJsonAsync("/api/v1/me/notification-preferences", new { changes = new[] { new { category = "TrainerChanges", channel = "Push", enabled = false } } }, Ct);
        saved.StatusCode.ShouldBe(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(Ct));

        var blocked = new MemberBlockedFromBooking(Guid.CreateVersion7(), member, DateTimeOffset.UtcNow.AddDays(7), 3, DateTimeOffset.UtcNow);
        await DeliverAsync(desk.Gym, blocked);
        await DeliverAsync(desk.Gym, blocked); // redelivered by the outbox: nothing new
        await DeliverAsync(desk.Gym, new TrainerChangeScheduled(Guid.CreateVersion7(), member, marko, elena, DateTimeOffset.UtcNow.AddDays(20), DateTimeOffset.UtcNow));

        var me = _world.Client(memberUser);
        var inbox = await me.GetFromJsonAsync<JsonElement>("/api/v1/me/notifications", Ct);
        inbox.GetProperty("items").EnumerateArray().Select(n => n.GetProperty("type").GetString()).ShouldBe(["trainer_change_member", "member_blocked"], "newest first");
        inbox.GetProperty("items")[0].GetProperty("title").GetString()!.ShouldStartWith("Нов тренер од", customMessage: "in the member's language (mk)");
        inbox.GetProperty("items")[0].GetProperty("body").GetString()!.ShouldContain("Ana Petrovska", customMessage: "the new trainer's name");
        (await TestData.ScalarAsync<long>(Admin,
            "SELECT count(*) FROM notifications.notification_deliveries d JOIN notifications.notifications n ON n.id = d.notification_id WHERE n.user_id = $1 AND n.type = 'member_blocked' AND d.channel = 'Email'", memberUser))
            .ShouldBe(1, "a booking block goes out by email too (no push)");

        (await TestData.ScalarAsync<string>(Admin,
            "SELECT d.status || ':' || coalesce(d.skip_reason, '') FROM notifications.notification_deliveries d JOIN notifications.notifications n ON n.id = d.notification_id WHERE n.user_id = $1 AND d.channel = 'Push'", markoUser))
            .ShouldBe("Skipped:TurnedOff", "turned off: still in the inbox, never pushed");
        (await TestData.ScalarAsync<string>(Admin,
            "SELECT d.status FROM notifications.notification_deliveries d JOIN notifications.notifications n ON n.id = d.notification_id WHERE n.user_id = $1 AND d.channel = 'Push'", elenaUser))
            .ShouldBe("Pending", "Elena didn't turn it off");

        var marks = _world.Client(markoUser);
        (await marks.GetFromJsonAsync<JsonElement>("/api/v1/me/notifications", Ct)).GetProperty("items")[0].GetProperty("type").GetString().ShouldBe("trainer_change_leaving");
        (await _world.Client(elenaUser).GetFromJsonAsync<JsonElement>("/api/v1/me/notifications", Ct)).GetProperty("items")[0].GetProperty("type").GetString().ShouldBe("trainer_change_joining");

        // Paging, unread count, privacy, read.
        var first = await me.GetFromJsonAsync<JsonElement>("/api/v1/me/notifications?limit=1", Ct);
        first.GetProperty("items").GetArrayLength().ShouldBe(1);
        var next = await me.GetFromJsonAsync<JsonElement>($"/api/v1/me/notifications?limit=1&cursor={first.GetProperty("nextCursor").GetGuid()}", Ct);
        next.GetProperty("items")[0].GetProperty("type").GetString().ShouldBe("member_blocked");
        (await me.GetFromJsonAsync<JsonElement>("/api/v1/me/notifications/unread-count", Ct)).GetProperty("count").GetInt32().ShouldBe(2);
        var id = first.GetProperty("items")[0].GetProperty("id").GetGuid();
        (await marks.PostAsync(new Uri($"/api/v1/me/notifications/{id}/read", UriKind.Relative), null, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound, "someone else's");
        (await me.PostAsync(new Uri($"/api/v1/me/notifications/{id}/read", UriKind.Relative), null, Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await me.GetFromJsonAsync<JsonElement>("/api/v1/me/notifications/unread-count", Ct)).GetProperty("count").GetInt32().ShouldBe(1);
        (await me.PostAsync(new Uri("/api/v1/me/notifications/read-all", UriKind.Relative), null, Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await me.GetFromJsonAsync<JsonElement>("/api/v1/me/notifications/unread-count", Ct)).GetProperty("count").GetInt32().ShouldBe(0);

        // Deleting the account deletes the inbox.
        await DeliverAsync(desk.Gym, new UserDeleted(memberUser, DateTimeOffset.UtcNow));
        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM notifications.notifications WHERE user_id = $1", memberUser)).ShouldBe(0);
    }
}
