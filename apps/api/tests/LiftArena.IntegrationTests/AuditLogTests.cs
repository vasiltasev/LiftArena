using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LiftArena.Identity.Contracts;
using LiftArena.SharedKernel.Auditing;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Domain;
using LiftArena.Tenancy.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace LiftArena.IntegrationTests;

/// <summary>
/// #182: the audit log. Entries ride the same SaveChanges as the change, the app's database role can only add and read
/// them, and the page shows each role what it may see. The per-action entries are checked in each feature's own tests.
/// </summary>
public class AuditLogTests(DatabaseFixture fixture)
{
    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Owners_page_through_entries_newest_first_with_names_and_filters()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var ownerUser = await AccountAsync("Vasil", "Tasev");
        var owner = await TestData.AddUserToGymAsync(Admin, gym, ownerUser, "Active", null, "Owner");
        var member = await TestData.AddUserToGymAsync(Admin, gym, await AccountAsync("Ana", "Petrovska"), "Active", null, "Member");
        var client = fixture.Api.ClientFor(ownerUser);

        foreach (var status in new[] { "Suspended", "Active", "Suspended" })
        {
            (await client.PatchAsJsonAsync($"/api/v1/gyms/{gym}/members/{member}", new { status }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        (await client.PatchAsJsonAsync($"/api/v1/gyms/{gym}/members/{member}", new { status = "Suspended" }, Ct)).StatusCode
            .ShouldBe(HttpStatusCode.OK, "no change, so no entry");

        var page = await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/audit-log?limit=2", Ct);
        var items = page.GetProperty("items").EnumerateArray().ToList();
        items.Select(i => i.GetProperty("action").GetString()).ShouldBe([AuditActions.MemberSuspended, AuditActions.MemberReinstated]);
        items[0].GetProperty("actor").GetProperty("name").GetString().ShouldBe("Vasil Tasev");
        items[0].GetProperty("actor").GetProperty("gymUserId").GetGuid().ShouldBe(owner);
        items[0].GetProperty("subject").GetProperty("name").GetString().ShouldBe("Ana Petrovska");
        items[0].GetProperty("before").GetProperty("status").GetString().ShouldBe("Active");
        items[0].GetProperty("after").GetProperty("status").GetString().ShouldBe("Suspended");

        var cursor = page.GetProperty("nextCursor").GetGuid();
        var rest = await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/audit-log?limit=2&cursor={cursor}", Ct);
        rest.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("action").GetString()).ShouldBe([AuditActions.MemberSuspended]);
        rest.GetProperty("nextCursor").ValueKind.ShouldBe(JsonValueKind.Null);

        (await CountAsync(client, gym, $"action={AuditActions.MemberSuspended}")).ShouldBe(2);
        (await CountAsync(client, gym, $"actorId={owner}")).ShouldBe(3);
        (await CountAsync(client, gym, $"actorId={member}")).ShouldBe(0);
        (await CountAsync(client, gym, "to=2020-01-01T00:00:00Z")).ShouldBe(0);
        (await CountAsync(client, gym, $"from={Uri.EscapeDataString(DateTimeOffset.UtcNow.AddHours(-1).ToString("O"))}")).ShouldBe(3);
    }

    [Fact]
    public async Task Managers_see_their_locations_gym_wide_entries_and_their_own_actions_but_not_the_owners_money()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var owner = await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"]);
        var manager = await TestData.AddPersonAsync(Admin, gym, roles: ["Manager"]);
        var desk = await TestData.AddPersonAsync(Admin, gym, roles: ["FrontDesk"]);
        var (mine, other) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        foreach (var location in new[] { mine, other })
        {
            await TestData.ExecuteAsync(
                Admin,
                "INSERT INTO tenancy.locations (id, gym_id, name, time_zone, is_active, created_at, updated_at) VALUES ($1, $2, 'Centar', 'Europe/Skopje', true, now(), now())",
                location, gym);
        }

        await TestData.AssignLocationAsync(Admin, gym, manager.GymUserId, mine);

        await EntryAsync(gym, "at.mine", owner.GymUserId, mine, ownerOnly: false);
        await EntryAsync(gym, "at.other", owner.GymUserId, other, ownerOnly: false);
        await EntryAsync(gym, "gym.wide", owner.GymUserId, null, ownerOnly: false);
        await EntryAsync(gym, "owner.money", owner.GymUserId, null, ownerOnly: true);
        await EntryAsync(gym, "manager.money", manager.GymUserId, null, ownerOnly: true);

        (await ActionsAsync(owner.UserId, gym)).ShouldBe(["manager.money", "owner.money", "gym.wide", "at.other", "at.mine"]);
        (await ActionsAsync(manager.UserId, gym)).ShouldBe(["manager.money", "gym.wide", "at.mine"]);
        (await fixture.Api.ClientFor(desk.UserId).GetAsync(new Uri($"/api/v1/gyms/{gym}/audit-log", UriKind.Relative), Ct))
            .ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");

        var otherGym = await TestData.CreateGymAsync(Admin);
        var otherOwner = await TestData.AddPersonAsync(Admin, otherGym, roles: ["Owner"]);
        (await ActionsAsync(otherOwner.UserId, otherGym)).ShouldBeEmpty("another gym's entries never show");
    }

    [Fact]
    public async Task The_app_role_can_add_and_read_entries_but_never_change_or_delete_them()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var owner = await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"]);
        await EntryAsync(gym, "kept", owner.GymUserId, null, ownerOnly: false);

        await using var connection = new NpgsqlConnection(fixture.AppConnectionString);
        await connection.OpenAsync(Ct);
        await using (var set = new NpgsqlCommand($"SELECT set_config('app.current_gym_id', '{gym}', false)", connection))
        {
            await set.ExecuteNonQueryAsync(Ct);
        }

        await using (var insert = new NpgsqlCommand(
            "INSERT INTO audit.audit_log_entries (id, gym_id, action, entity_type, occurred_at, owner_only) VALUES (gen_random_uuid(), $1, 'added', 'Test', now(), false)",
            connection))
        {
            insert.Parameters.Add(new NpgsqlParameter { Value = gym });
            (await insert.ExecuteNonQueryAsync(Ct)).ShouldBe(1);
        }

        foreach (var sql in new[]
                 {
                     "UPDATE audit.audit_log_entries SET reason = 'rewritten'",
                     "DELETE FROM audit.audit_log_entries",
                     "TRUNCATE audit.audit_log_entries",
                 })
        {
            await using var command = new NpgsqlCommand(sql, connection);
            var error = await Should.ThrowAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct), sql);
            error.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege, sql);
        }

        (await AuditTrail.OfAsync(Admin, gym)).Select(r => r.Action).ShouldBe(["kept", "added"]);
    }

    [Fact]
    public async Task An_entry_is_saved_with_its_change_or_not_at_all()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var person = await TestData.AddPersonAsync(Admin, gym, roles: ["Member"]);

        using var scope = fixture.Api.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(gym);
        var db = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditLog>();

        // The same person joining twice breaks a unique index: the whole SaveChanges fails, its audit entry with it.
        db.GymUsers.Add(GymUser.Join(gym, person.UserId, DateTimeOffset.UtcNow));
        audit.Record(db, new AuditRecord("Test.Failed", "GymUser", person.GymUserId));
        await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
        db.ChangeTracker.Clear();

        audit.Record(db, new AuditRecord("Test.Saved", "GymUser", person.GymUserId, After: new { ok = true }));
        await db.SaveChangesAsync(Ct);

        (await AuditTrail.OfAsync(Admin, gym)).Select(r => r.Action).ShouldBe(["Test.Saved"]);
    }

    private async Task<int> CountAsync(HttpClient client, Guid gym, string query) =>
        (await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/audit-log?{query}", Ct)).GetProperty("items").GetArrayLength();

    private async Task<List<string?>> ActionsAsync(Guid userId, Guid gym) =>
        [.. (await fixture.Api.ClientFor(userId).GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/audit-log", Ct))
            .GetProperty("items").EnumerateArray().Select(i => i.GetProperty("action").GetString())];

    private Task EntryAsync(Guid gym, string action, Guid actor, Guid? location, bool ownerOnly) =>
        TestData.ExecuteAsync(
            Admin,
            """
            INSERT INTO audit.audit_log_entries (id, gym_id, location_id, actor_gym_user_id, action, entity_type, occurred_at, owner_only)
            VALUES ($1, $2, $3, $4, $5, 'Test', now(), $6)
            """,
            Guid.CreateVersion7(), gym, (object?)location ?? DBNull.Value, actor, action, ownerOnly);

    private async Task<Guid> AccountAsync(string first, string last)
    {
        var identity = fixture.Api.Services.CreateScope().ServiceProvider.GetRequiredService<IIdentityApi>();
        return (await identity.CreateConfirmedAccountAsync(new NewAccount(
            $"{first.ToLowerInvariant()}-{Guid.NewGuid():N}@example.com", "correct horse battery", first, last, "+38970111222", new DateOnly(1995, 4, 12),
            "Female", "mk", "Marko", "+38970999888"), Ct))!.Value;
    }
}
