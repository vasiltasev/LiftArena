using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LiftArena.Identity.Contracts;
using LiftArena.Notifications.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.IntegrationTests;

/// <summary>#187: targeted announcements. Each filter, language fallback, turned-off push, sending once, other gyms.</summary>
[Collection("Real outboxes")]
public class AnnouncementTests(DatabaseFixture fixture)
{
    private readonly CheckInWorld _world = new(fixture);

    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_filter_narrows_the_audience_and_other_gyms_are_never_included()
    {
        var w = await WorldAsync();
        async Task<int> Count(object audience)
        {
            var response = await w.Owner.PostAsJsonAsync($"/api/v1/gyms/{w.Desk.Gym}/announcements/preview", audience, Ct);
            response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
            return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("count").GetInt32();
        }

        (await Count(new { roles = new[] { "Member" } })).ShouldBe(2, "Ana and Bojan");
        (await Count(new { roles = new[] { "FrontDesk" } })).ShouldBe(1);
        (await Count(new { locationIds = new[] { w.Desk.Location } })).ShouldBe(1, "the desk works there");
        (await Count(new { roles = new[] { "Member" }, statuses = new[] { "Active" } })).ShouldBe(1, "only Ana bought");
        (await Count(new { roles = new[] { "Member" }, statuses = new[] { "Never" } })).ShouldBe(1, "Bojan never had one");
        (await Count(new { offerIds = new[] { w.Desk.Monthly } })).ShouldBe(1);
        (await Count(new { offerIds = new[] { w.Desk.DayPass } })).ShouldBe(0);
        (await Count(new { people = new[] { w.Bojan } })).ShouldBe(1);
        (await Count(new { joinedWithinDays = 1, roles = new[] { "Member" } })).ShouldBe(2);
        (await Count(new { trainerGymUserIds = new[] { w.Trainer } })).ShouldBe(1, "Bojan trains with him");
        (await Count(new { roles = new[] { "Member" }, inactiveDays = 30 })).ShouldBe(2, "nobody came yet");

        // Ana comes in (manual check-in uses the Access service): she is active and has used the service.
        (await _world.Client(w.Desk.DeskUserId).PostAsJsonAsync($"/api/v1/gyms/{w.Desk.Gym}/checkins/manual", new { gymUserId = w.Desk.MemberGymUserId, locationId = w.Desk.Location }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        (await Count(new { roles = new[] { "Member" }, inactiveDays = 30 })).ShouldBe(1, "only Bojan is inactive now");
        (await Count(new { serviceIds = new[] { w.AccessService }, usedWithinDays = 7 })).ShouldBe(1);

        // Someone from another gym, hand-picked, never gets in.
        var other = await _world.DeskAsync(Ct);
        (await Count(new { people = new[] { other.MemberGymUserId } })).ShouldBe(0);

        (await w.Owner.PostAsJsonAsync($"/api/v1/gyms/{w.Desk.Gym}/announcements/preview", new { statuses = new[] { "Rich" } }, Ct))
            .ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");
        (await _world.Client(w.Desk.DeskUserId).PostAsJsonAsync($"/api/v1/gyms/{w.Desk.Gym}/announcements/preview", new { }, Ct))
            .ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");
    }

    [Fact]
    public async Task Sending_now_reaches_each_person_in_their_language_and_respects_turned_off_push()
    {
        var w = await WorldAsync();
        await TestData.ExecuteAsync(Admin,
            "INSERT INTO notifications.notification_preferences (id, user_id, category, channel, enabled, created_at, updated_at) VALUES (gen_random_uuid(), $1, 'Announcements', 'Push', false, now(), now())",
            w.BojanUserId);

        // Written in English only: Bojan (Macedonian) gets the English text.
        var englishOnly = await CreateAsync(w, new { titleEn = "Closed on Monday", bodyEn = "Holiday.", audience = new { roles = new[] { "Member" } }, sendEmail = false });
        englishOnly.GetProperty("recipientCount").GetInt32().ShouldBe(2);
        (await TitleAsync(w.BojanUserId, englishOnly)).ShouldBe("Closed on Monday");
        (await TestData.ScalarAsync<string>(Admin,
            "SELECT d.status FROM notifications.notification_deliveries d JOIN notifications.notifications n ON n.id = d.notification_id WHERE n.user_id = $1 AND d.channel = 'Push'", w.BojanUserId))
            .ShouldBe("Skipped", "push turned off: in the inbox only");

        // Both languages: each person gets theirs.
        var both = await CreateAsync(w, new
        {
            titleMk = "Нова сауна", bodyMk = "Од понеделник.", titleEn = "New sauna", bodyEn = "From Monday.", audience = new { roles = new[] { "Member" } }, sendEmail = true,
        });
        (await TitleAsync(w.BojanUserId, both)).ShouldBe("Нова сауна");
        (await TitleAsync(w.Desk.MemberUserId, both)).ShouldBe("New sauna");
        (await TestData.ScalarAsync<long>(Admin,
            "SELECT count(*) FROM notifications.notification_deliveries d JOIN notifications.notifications n ON n.id = d.notification_id WHERE n.dedupe_key LIKE $1 AND d.channel = 'Email'",
            $"announcement:{both.GetProperty("id").GetGuid()}:%")).ShouldBe(2, "email chosen");
        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM notifications.announcement_recipients WHERE announcement_id = $1", both.GetProperty("id").GetGuid())).ShouldBe(2);

        (await w.Owner.PostAsJsonAsync($"/api/v1/gyms/{w.Desk.Gym}/announcements", new { audience = new { } }, Ct))
            .ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");
    }

    [Fact]
    public async Task A_scheduled_announcement_is_sent_once_when_due_and_can_be_cancelled_before()
    {
        var w = await WorldAsync();
        var scheduled = await CreateAsync(w, new { titleEn = "Tomorrow", bodyEn = "See you.", audience = new { people = new[] { w.Bojan } }, sendEmail = false, scheduledFor = DateTimeOffset.UtcNow.AddHours(2) });
        scheduled.GetProperty("sentAt").ValueKind.ShouldBe(JsonValueKind.Null);
        var cancelled = await CreateAsync(w, new { titleEn = "Never", bodyEn = "x", audience = new { people = new[] { w.Bojan } }, sendEmail = false, scheduledFor = DateTimeOffset.UtcNow.AddHours(2) });
        (await w.Owner.PostAsync(new Uri($"/api/v1/gyms/{w.Desk.Gym}/announcements/{cancelled.GetProperty("id").GetGuid()}/cancel", UriKind.Relative), null, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        await TestData.ExecuteAsync(Admin, "UPDATE notifications.announcements SET scheduled_for = now() - interval '1 minute' WHERE tenant_gym_id = $1", w.Desk.Gym);
        await Task.WhenAll(Enumerable.Range(0, 3).Select(async _ =>
        {
            using var scope = fixture.Api.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<INotificationsApi>().SendDueAsync(Ct);
        }));

        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM notifications.notifications WHERE user_id = $1 AND title = 'Tomorrow'", w.BojanUserId)).ShouldBe(1);
        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM notifications.notifications WHERE user_id = $1 AND title = 'Never'", w.BojanUserId)).ShouldBe(0);
        var list = await w.Owner.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{w.Desk.Gym}/announcements", Ct);
        list.EnumerateArray().Single(a => a.GetProperty("id").GetGuid() == scheduled.GetProperty("id").GetGuid()).GetProperty("recipientCount").GetInt32().ShouldBe(1);
    }

    [Fact]
    public async Task An_audience_is_saved_under_a_name_for_this_gym_only_and_can_be_forgotten()
    {
        var w = await WorldAsync();
        var url = $"/api/v1/gyms/{w.Desk.Gym}/saved-audiences";
        var saved = await w.Owner.PostAsJsonAsync(url, new { name = " Members who never bought ", audience = new { roles = new[] { "Member" }, statuses = new[] { "Never" } } }, Ct);
        saved.StatusCode.ShouldBe(HttpStatusCode.Created, await saved.Content.ReadAsStringAsync(Ct));
        var id = (await saved.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        (await w.Owner.PostAsJsonAsync(url, new { name = "Members who never bought", audience = new { } }, Ct)).ShouldBeProblem(HttpStatusCode.Conflict, "notifications.audience_name_taken");
        (await w.Owner.PostAsJsonAsync(url, new { name = "Rich", audience = new { statuses = new[] { "Rich" } } }, Ct)).ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");

        var list = await w.Owner.GetFromJsonAsync<JsonElement>(url, Ct);
        var only = list.EnumerateArray().ShouldHaveSingleItem();
        only.GetProperty("name").GetString().ShouldBe("Members who never bought");
        only.GetProperty("audience").GetProperty("statuses").EnumerateArray().Select(x => x.GetString()).ShouldBe(["Never"]);

        // Another gym sees none of it and can't delete it.
        var other = await _world.DeskAsync(Ct);
        var otherOwner = await _world.AccountAsync(Ct);
        await TestData.AddUserToGymAsync(Admin, other.Gym, otherOwner, "Active", null, "Owner");
        var stranger = fixture.Api.ClientFor(otherOwner);
        (await stranger.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{other.Gym}/saved-audiences", Ct)).GetArrayLength().ShouldBe(0);
        (await stranger.DeleteAsync(new Uri($"/api/v1/gyms/{other.Gym}/saved-audiences/{id}", UriKind.Relative), Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "notifications.audience_not_found");

        (await w.Owner.DeleteAsync(new Uri($"{url}/{id}", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await w.Owner.GetFromJsonAsync<JsonElement>(url, Ct)).GetArrayLength().ShouldBe(0);
    }

    private sealed record World(CheckInWorld.Desk Desk, HttpClient Owner, Guid Bojan, Guid BojanUserId, Guid Trainer, Guid AccessService);

    private async Task<World> WorldAsync()
    {
        var desk = await _world.DeskAsync(Ct);
        await _world.SellAsync(desk, desk.Monthly, Ct);
        var owner = await TestData.AddPersonAsync(Admin, desk.Gym, roles: ["Owner"]);
        var identity = fixture.Api.Services.CreateScope().ServiceProvider.GetRequiredService<IIdentityApi>();
        var bojanUser = (await identity.CreateConfirmedAccountAsync(new NewAccount(
            $"bojan-{Guid.NewGuid():N}@example.com", "correct horse battery", "Bojan", "Angelov", "+38970111222", new DateOnly(1990, 1, 1), "Male", "mk", "Marko", "+38970999888"), Ct))!.Value;
        var bojan = await TestData.AddUserToGymAsync(Admin, desk.Gym, bojanUser, "Active", null, "Member");
        var trainer = await TestData.AddPersonAsync(Admin, desk.Gym, roles: ["Trainer"]);
        await TestData.ExecuteAsync(Admin,
            "INSERT INTO billing.trainer_assignments (id, gym_id, trainer_gym_user_id, member_gym_user_id, type, starts_at, created_at, updated_at) VALUES (gen_random_uuid(), $1, $2, $3, 'Personal', now() - interval '1 day', now(), now())",
            desk.Gym, trainer.GymUserId, bojan);
        var access = await TestData.ScalarAsync<Guid>(Admin, "SELECT id FROM billing.services WHERE gym_id = $1 AND kind = 'Access'", desk.Gym);
        return new World(desk, fixture.Api.ClientFor(owner.UserId), bojan, bojanUser, trainer.GymUserId, access);
    }

    private async Task<JsonElement> CreateAsync(World w, object body)
    {
        var response = await w.Owner.PostAsJsonAsync($"/api/v1/gyms/{w.Desk.Gym}/announcements", body, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private Task<string> TitleAsync(Guid userId, JsonElement announcement) =>
        TestData.ScalarAsync<string>(Admin, "SELECT title FROM notifications.notifications WHERE user_id = $1 AND dedupe_key = $2",
            userId, $"announcement:{announcement.GetProperty("id").GetGuid()}:{userId}");
}
