using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LiftArena.Identity.Contracts;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.IntegrationTests;

/// <summary>#185: who may write to whom, the gym's shared inbox, read marks, blocks, reports, other gyms.</summary>
public class MessagingTests(DatabaseFixture fixture)
{
    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_member_writes_to_the_gym_the_desk_answers_and_unread_counts_follow()
    {
        var w = await WorldAsync();
        var conversation = await StartAsync(w.Member, w.Gym, new { });
        conversation.GetProperty("type").GetString().ShouldBe("MemberGym");
        (await StartAsync(w.Member, w.Gym, new { })).GetProperty("id").GetGuid().ShouldBe(Id(conversation), "one conversation with the gym");
        await SendAsync(w.Member, w.Gym, Id(conversation), "Is the sauna open tonight?");

        var inbox = await w.Desk.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{w.Gym}/inbox", Ct);
        inbox[0].GetProperty("unread").GetInt32().ShouldBe(1);
        inbox[0].GetProperty("member").GetProperty("name").GetString().ShouldBe("Ana Petrovska");
        inbox[0].GetProperty("lastMessagePreview").GetString().ShouldBe("Is the sauna open tonight?");

        await SendAsync(w.Desk, w.Gym, Id(conversation), "Yes, until 22:00.");
        var mine = await w.Member.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{w.Gym}/conversations", Ct);
        mine[0].GetProperty("unread").GetInt32().ShouldBe(1);
        (await w.Desk.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{w.Gym}/inbox", Ct))[0].GetProperty("unread").GetInt32().ShouldBe(0, "answering reads it");

        (await w.Member.PostAsync(new Uri($"/api/v1/gyms/{w.Gym}/conversations/{Id(conversation)}/read", UriKind.Relative), null, Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await w.Member.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{w.Gym}/conversations", Ct))[0].GetProperty("unread").GetInt32().ShouldBe(0);
        var page = await w.Desk.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{w.Gym}/conversations/{Id(conversation)}/messages", Ct);
        page.GetProperty("items").EnumerateArray().Select(m => m.GetProperty("body").GetString()).ShouldBe(["Yes, until 22:00.", "Is the sauna open tonight?"]);
        page.GetProperty("otherSideReadAt").ValueKind.ShouldNotBe(JsonValueKind.Null, "the member has seen the answer");

        // Another gym's people see nothing of it.
        var other = await TestData.CreateGymAsync(Admin);
        var otherDesk = fixture.Api.ClientFor((await TestData.AddPersonAsync(Admin, other, roles: ["FrontDesk"])).UserId);
        (await otherDesk.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{other}/inbox", Ct)).GetArrayLength().ShouldBe(0);
        (await otherDesk.GetAsync(new Uri($"/api/v1/gyms/{other}/conversations/{Id(conversation)}/messages", UriKind.Relative), Ct))
            .ShouldBeProblem(HttpStatusCode.NotFound, "messaging.conversation_not_found");
    }

    [Fact]
    public async Task Members_write_to_trainers_and_trainers_write_first_only_to_their_members()
    {
        var w = await WorldAsync();
        (await w.Member.PostAsJsonAsync($"/api/v1/gyms/{w.Gym}/conversations", new { staffGymUserId = w.DeskGymUserId }, Ct))
            .ShouldBeProblem(HttpStatusCode.Forbidden, "messaging.cant_write_to");
        var contacts = await w.Member.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{w.Gym}/conversations/contacts", Ct);
        contacts.EnumerateArray().Select(c => $"{c.GetProperty("name").GetString()} {c.GetProperty("role").GetString()}").ShouldBe(["Marko Ilievski Trainer"], "no desk staff");
        var withTrainer = await StartAsync(w.Member, w.Gym, new { staffGymUserId = w.TrainerGymUserId });
        withTrainer.GetProperty("staff").GetProperty("name").GetString().ShouldBe("Marko Ilievski");

        var bojan = await TestData.AddUserToGymAsync(Admin, w.Gym, await AccountAsync("Bojan", "Angelov"), "Active", null, "Member");
        (await w.Trainer.PostAsJsonAsync($"/api/v1/gyms/{w.Gym}/conversations", new { memberGymUserId = bojan }, Ct))
            .ShouldBeProblem(HttpStatusCode.Forbidden, "messaging.cant_write_to");
        await TestData.ExecuteAsync(Admin,
            "INSERT INTO billing.trainer_assignments (id, gym_id, trainer_gym_user_id, member_gym_user_id, type, starts_at, created_at, updated_at) VALUES (gen_random_uuid(), $1, $2, $3, 'Personal', now() - interval '1 day', now(), now())",
            w.Gym, w.TrainerGymUserId, bojan);
        (await StartAsync(w.Trainer, w.Gym, new { memberGymUserId = bojan })).GetProperty("type").GetString().ShouldBe("MemberStaff");

        // The desk doesn't read a member's private conversation with a trainer.
        (await w.Desk.GetAsync(new Uri($"/api/v1/gyms/{w.Gym}/conversations/{Id(withTrainer)}/messages", UriKind.Relative), Ct))
            .ShouldBeProblem(HttpStatusCode.NotFound, "messaging.conversation_not_found");
    }

    [Fact]
    public async Task Blocks_stop_the_member_reports_reach_the_managers_and_only_own_messages_change()
    {
        var w = await WorldAsync();
        var conversation = Id(await StartAsync(w.Member, w.Gym, new { staffGymUserId = w.TrainerGymUserId }));
        var sent = await SendAsync(w.Member, w.Gym, conversation, "Hello");
        var url = $"/api/v1/gyms/{w.Gym}";

        (await w.Trainer.PatchAsJsonAsync($"{url}/messages/{Id(sent)}", new { body = "Changed" }, Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "messaging.message_not_found");
        (await w.Member.PatchAsJsonAsync($"{url}/messages/{Id(sent)}", new { body = "Hello again" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await w.Member.PostAsync(new Uri($"{url}/conversations/{conversation}/block", UriKind.Relative), null, Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "messaging.conversation_not_found");
        (await w.Trainer.PostAsync(new Uri($"{url}/conversations/{conversation}/block", UriKind.Relative), null, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await Send(w.Member, url, conversation, "Why?")).ShouldBeProblem(HttpStatusCode.Conflict, "messaging.blocked");
        (await Send(w.Trainer, url, conversation, "Please stop.")).StatusCode.ShouldBe(HttpStatusCode.Created, "the staff side can still write");

        var manager = fixture.Api.ClientFor((await TestData.AddPersonAsync(Admin, w.Gym, roles: ["Manager"])).UserId);
        (await manager.GetFromJsonAsync<JsonElement>($"{url}/conversations/reported", Ct)).GetArrayLength().ShouldBe(0);
        (await manager.GetAsync(new Uri($"{url}/conversations/{conversation}/messages", UriKind.Relative), Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "messaging.conversation_not_found");
        (await w.Trainer.PostAsJsonAsync($"{url}/conversations/{conversation}/report", new { reason = "Abusive messages" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var reported = await manager.GetFromJsonAsync<JsonElement>($"{url}/conversations/reported", Ct);
        reported[0].GetProperty("reportReason").GetString().ShouldBe("Abusive messages");
        (await manager.GetAsync(new Uri($"{url}/conversations/{conversation}/messages", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.OK, "managers read it now");
        (await Send(manager, url, conversation, "Hi")).ShouldBeProblem(HttpStatusCode.NotFound, "messaging.conversation_not_found"); // reads, but doesn't write

        (await w.Member.DeleteAsync(new Uri($"{url}/messages/{Id(sent)}", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var page = await w.Trainer.GetFromJsonAsync<JsonElement>($"{url}/conversations/{conversation}/messages", Ct);
        var deleted = page.GetProperty("items").EnumerateArray().Single(m => Id(m) == Id(sent));
        deleted.GetProperty("deleted").GetBoolean().ShouldBeTrue();
        deleted.GetProperty("body").GetString().ShouldBe("");
    }

    [Fact]
    public async Task A_message_notifies_the_other_side_and_account_deletion_empties_the_senders_messages()
    {
        var w = await WorldAsync();
        var conversation = Id(await StartAsync(w.Member, w.Gym, new { staffGymUserId = w.TrainerGymUserId }));
        await SendAsync(w.Trainer, w.Gym, conversation, "See you at 18:00!");

        using (var scope = fixture.Api.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(w.Gym);
            var sentEvent = await TestData.ScalarAsync<string>(Admin, "SELECT payload::text FROM messaging.outbox_messages WHERE tenant_gym_id = $1 AND type = 'messaging.message_sent'", w.Gym);
            var message = JsonSerializer.Deserialize<LiftArena.Messaging.Contracts.MessageSent>(sentEvent, JsonSerializerOptions.Web)!;
            foreach (var handler in scope.ServiceProvider.GetServices<IDomainEventHandler<LiftArena.Messaging.Contracts.MessageSent>>())
            {
                await handler.HandleAsync(message, Ct);
            }
        }

        (await TestData.ScalarAsync<string>(Admin, "SELECT body FROM notifications.notifications WHERE user_id = $1 AND type = 'message_received'", w.MemberUserId))
            .ShouldBe("See you at 18:00!");

        using (var scope = fixture.Api.Services.CreateScope())
        {
            var handler = scope.ServiceProvider.GetServices<IDomainEventHandler<UserDeleted>>().Single(h => h.GetType().Name == "EmptyMessagesOfDeletedUser");
            await handler.HandleAsync(new UserDeleted(w.TrainerUserId, DateTimeOffset.UtcNow), Ct);
        }

        (await TestData.ScalarAsync<string>(Admin, "SELECT body FROM messaging.messages WHERE conversation_id = $1", conversation)).ShouldBe("");
        (await TestData.ScalarAsync<bool>(Admin, "SELECT deleted_at IS NOT NULL FROM messaging.messages WHERE conversation_id = $1", conversation)).ShouldBeTrue();
    }

    private sealed record World(Guid Gym, HttpClient Member, Guid MemberUserId, HttpClient Trainer, Guid TrainerUserId, Guid TrainerGymUserId, HttpClient Desk, Guid DeskGymUserId);

    private async Task<World> WorldAsync()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var memberUser = await AccountAsync("Ana", "Petrovska");
        await TestData.AddUserToGymAsync(Admin, gym, memberUser, "Active", null, "Member");
        var trainerUser = await AccountAsync("Marko", "Ilievski");
        var trainer = await TestData.AddUserToGymAsync(Admin, gym, trainerUser, "Active", null, "Trainer");
        var deskUser = await AccountAsync("Elena", "Kostova");
        var desk = await TestData.AddUserToGymAsync(Admin, gym, deskUser, "Active", null, "FrontDesk");
        return new World(gym, fixture.Api.ClientFor(memberUser), memberUser, fixture.Api.ClientFor(trainerUser), trainerUser, trainer, fixture.Api.ClientFor(deskUser), desk);
    }

    private async Task<JsonElement> StartAsync(HttpClient client, Guid gym, object body)
    {
        var response = await client.PostAsJsonAsync($"/api/v1/gyms/{gym}/conversations", body, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private Task<HttpResponseMessage> Send(HttpClient client, string url, Guid conversation, string body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"{url}/conversations/{conversation}/messages") { Content = JsonContent.Create(new { body }) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        return client.SendAsync(request, Ct);
    }

    private async Task<JsonElement> SendAsync(HttpClient client, Guid gym, Guid conversation, string body)
    {
        var response = await Send(client, $"/api/v1/gyms/{gym}", conversation, body);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static Guid Id(JsonElement element) => element.GetProperty("id").GetGuid();

    private async Task<Guid> AccountAsync(string first, string last)
    {
        var identity = fixture.Api.Services.CreateScope().ServiceProvider.GetRequiredService<IIdentityApi>();
        return (await identity.CreateConfirmedAccountAsync(new NewAccount(
            $"{first.ToLowerInvariant()}-{Guid.NewGuid():N}@example.com", "correct horse battery", first, last, "+38970111222", new DateOnly(1995, 4, 12),
            "Female", "mk", "Marko", "+38970999888"), Ct))!.Value;
    }
}
