using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LiftArena.Identity.Contracts;
using LiftArena.SharedKernel.Messaging;
using LiftArena.Training.Contracts;
using LiftArena.Training.Features;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.IntegrationTests;

/// <summary>#183: workout logging. The person's own logbook, the assigned trainer's access, edit rights, one open workout.</summary>
public class TrainingTests(DatabaseFixture fixture)
{
    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Members_build_their_own_list_and_log_sets_with_last_time_and_records()
    {
        var w = await WorldAsync();
        var me = w.Member;

        var dips = await ExerciseAsync(me, "/api/v1/me/exercises", "Dips machine (triceps)");
        (await me.PostAsJsonAsync("/api/v1/me/exercises", new { name = "  dips MACHINE   (triceps) " }, Ct)).ShouldBeProblem(HttpStatusCode.Conflict, "training.exercise_name_taken");
        (await me.PostAsJsonAsync("/api/v1/me/exercises", new { name = " " }, Ct)).ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");
        var bench = await ExerciseAsync(me, "/api/v1/me/exercises", "Bench press");
        (await Names(me, "/api/v1/me/exercises?search=BENCH")).ShouldBe(["Bench press"]);

        // First workout: two sets, the second one copied from the first.
        var first = await StartAsync(me, w.Gym, HttpStatusCode.Created);
        (await StartAsync(me, w.Gym, HttpStatusCode.OK)).GetProperty("id").GetGuid().ShouldBe(first.GetProperty("id").GetGuid(), "one open workout");
        var withBench = await PostAsync(me, $"/api/v1/me/workouts/{Id(first)}/exercises", new { exerciseId = bench });
        var benchItem = withBench.GetProperty("exercises")[0].GetProperty("id").GetGuid();
        (await me.PostAsJsonAsync($"/api/v1/me/workout-exercises/{benchItem}/sets", new { }, Ct)).ShouldBeProblem(HttpStatusCode.BadRequest, "training.nothing_to_copy");
        await PostAsync(me, $"/api/v1/me/workout-exercises/{benchItem}/sets", new { reps = 8, weightKg = 60.5m });
        var copied = await PostAsync(me, $"/api/v1/me/workout-exercises/{benchItem}/sets", new { });
        var sets = copied.GetProperty("exercises")[0].GetProperty("sets");
        sets.EnumerateArray().Select(s => (s.GetProperty("reps").GetInt32(), s.GetProperty("weightKg").GetDecimal())).ShouldBe([(8, 60.5m), (8, 60.5m)]);
        sets[0].GetProperty("loggedByName").GetString().ShouldBe("Ana Petrovska");
        (await me.PostAsJsonAsync($"/api/v1/me/workout-exercises/{benchItem}/sets", new { reps = 0, weightKg = 1.0001m }, Ct)).ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");
        await PostAsync(me, $"/api/v1/me/workouts/{Id(first)}/finish", new { });
        (await me.GetAsync(new Uri("/api/v1/me/workouts/open", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        // Second workout: last time's sets are shown, a heavier single sets a new record.
        var second = await StartAsync(me, w.Gym, HttpStatusCode.Created);
        var again = await PostAsync(me, $"/api/v1/me/workouts/{Id(second)}/exercises", new { exerciseId = bench });
        again.GetProperty("exercises")[0].GetProperty("lastTime").EnumerateArray().Select(s => s.GetProperty("weightKg").GetDecimal()).ShouldBe([60.5m, 60.5m]);
        await PostAsync(me, $"/api/v1/me/workout-exercises/{again.GetProperty("exercises")[0].GetProperty("id").GetGuid()}/sets", new { reps = 1, weightKg = 80 });

        var progress = await me.GetFromJsonAsync<JsonElement>($"/api/v1/me/exercises/{bench}/progress", Ct);
        progress.GetProperty("heaviestKg").GetDecimal().ShouldBe(80m);
        progress.GetProperty("estimatedOneRepMaxKg").GetDecimal().ShouldBe(80m, "60.5 × (1 + 8/30) = 76.6 < 80");
        (await me.GetFromJsonAsync<JsonElement>($"/api/v1/me/exercises/{dips}/progress", Ct)).GetProperty("heaviestKg").ValueKind.ShouldBe(JsonValueKind.Null);

        // Renaming keeps the history; archiving hides it from the list.
        (await me.PatchAsJsonAsync($"/api/v1/me/exercises/{bench}", new { name = "Bench press (barbell)" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var history = await me.GetFromJsonAsync<JsonElement>("/api/v1/me/workouts", Ct);
        history.GetProperty("items")[1].GetProperty("exerciseNames").EnumerateArray().Select(n => n.GetString()).ShouldBe(["Bench press (barbell)"]);
        await PostAsync(me, $"/api/v1/me/exercises/{dips}/archive", new { });
        (await Names(me, "/api/v1/me/exercises")).ShouldBe(["Bench press (barbell)"]);

        // The calendar: both workouts are on their day; a range over two months is refused; strangers see none.
        var date = first.GetProperty("date").GetString()!;
        var day = DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture);
        var days = await me.GetFromJsonAsync<JsonElement>($"/api/v1/me/workouts/days?from={day.AddDays(-3):yyyy-MM-dd}&to={day.AddDays(3):yyyy-MM-dd}", Ct);
        days.EnumerateArray().Select(d => (d.GetProperty("date").GetString(), d.GetProperty("workoutId").GetGuid())).ShouldBe([(date, Id(first)), (date, Id(second))]);
        (await me.GetAsync(new Uri($"/api/v1/me/workouts/days?from={day:yyyy-MM-dd}&to={day.AddDays(70):yyyy-MM-dd}", UriKind.Relative), Ct))
            .ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");

        // Someone else's workout and sets are invisible.
        var stranger = fixture.Api.ClientFor(await AccountAsync("Bojan", "Angelov"));
        (await stranger.GetAsync(new Uri($"/api/v1/me/workouts/{Id(second)}", UriKind.Relative), Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "training.workout_not_found");
        var setId = copied.GetProperty("exercises")[0].GetProperty("sets")[0].GetProperty("id").GetGuid();
        (await stranger.DeleteAsync(new Uri($"/api/v1/me/sets/{setId}", UriKind.Relative), Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "training.set_not_found");
        (await stranger.PostAsJsonAsync("/api/v1/me/workouts", new { gymId = w.Gym }, Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "training.not_at_this_gym");
        (await stranger.GetFromJsonAsync<JsonElement>($"/api/v1/me/workouts/days?from={day:yyyy-MM-dd}&to={day:yyyy-MM-dd}", Ct)).GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task The_assigned_trainer_logs_into_the_same_workout_and_changes_only_their_own_sets()
    {
        var w = await WorldAsync();
        var trainer = w.TrainerClient;
        var url = $"/api/v1/gyms/{w.Gym}/members/{w.MemberGymUserId}";

        // The member starts; the trainer joins the same workout and creates an exercise in the member's list.
        var started = await StartAsync(w.Member, w.Gym, HttpStatusCode.Created);
        var joined = await PostAsync(trainer, $"{url}/workouts", new { });
        Id(joined).ShouldBe(Id(started));
        joined.GetProperty("trainingMode").GetString().ShouldBe("Personal");
        var squat = await ExerciseAsync(trainer, $"{url}/exercises", "Squat");
        (await Names(w.Member, "/api/v1/me/exercises")).ShouldBe(["Squat"], "it goes into the member's own list");

        var withSquat = await PostAsync(trainer, $"{url}/workouts/{Id(joined)}/exercises", new { exerciseId = squat });
        var item = withSquat.GetProperty("exercises")[0].GetProperty("id").GetGuid();
        var byTrainer = (await PostAsync(trainer, $"{url}/workout-exercises/{item}/sets", new { reps = 5, weightKg = 100 }))
            .GetProperty("exercises")[0].GetProperty("sets")[0];
        byTrainer.GetProperty("loggedByName").GetString().ShouldBe("Marko Ilievski");
        var byMember = (await PostAsync(w.Member, $"/api/v1/me/workout-exercises/{item}/sets", new { reps = 5, weightKg = 90 }))
            .GetProperty("exercises")[0].GetProperty("sets")[1];

        // The trainer sees what they may change; the member may change everything.
        var seen = await trainer.GetFromJsonAsync<JsonElement>($"{url}/workouts/open", Ct);
        seen.GetProperty("exercises")[0].GetProperty("sets").EnumerateArray().Select(s => s.GetProperty("canEdit").GetBoolean()).ShouldBe([true, false]);
        (await trainer.PatchAsJsonAsync($"{url}/sets/{byMember.GetProperty("id").GetGuid()}", new { reps = 6 }, Ct)).ShouldBeProblem(HttpStatusCode.Forbidden, "training.not_your_entry");
        (await trainer.PatchAsJsonAsync($"{url}/sets/{byTrainer.GetProperty("id").GetGuid()}", new { reps = 6 }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await w.Member.DeleteAsync(new Uri($"/api/v1/me/sets/{byTrainer.GetProperty("id").GetGuid()}", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var left = await w.Member.GetFromJsonAsync<JsonElement>($"/api/v1/me/workouts/{Id(joined)}", Ct);
        left.GetProperty("exercises")[0].GetProperty("sets").EnumerateArray().Select(s => s.GetProperty("setNumber").GetInt32()).ShouldBe([1], "numbered again");

        // The trainer reads the whole history, but writes only into the open workout.
        await PostAsync(w.Member, $"/api/v1/me/workouts/{Id(joined)}/finish", new { });
        (await trainer.GetFromJsonAsync<JsonElement>($"{url}/workouts", Ct)).GetProperty("items").GetArrayLength().ShouldBe(1);
        (await trainer.PostAsJsonAsync($"{url}/workout-exercises/{item}/sets", new { reps = 5, weightKg = 100 }, Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "training.workout_not_found");
    }

    [Fact]
    public async Task Only_the_currently_assigned_trainer_gets_in_and_loses_access_when_the_assignment_ends()
    {
        var w = await WorldAsync();
        var url = $"/api/v1/gyms/{w.Gym}/members/{w.MemberGymUserId}";
        await StartAsync(w.Member, w.Gym, HttpStatusCode.Created);
        (await w.TrainerClient.GetAsync(new Uri($"{url}/workouts", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        // Another trainer at the gym isn't assigned to her.
        var other = await TestData.AddUserToGymAsync(Admin, w.Gym, await AccountAsync("Elena", "Kostova"), "Active", null, "Trainer");
        var otherClient = fixture.Api.ClientFor(await TestData.ScalarAsync<Guid>(Admin, "SELECT user_id FROM tenancy.gym_users WHERE id = $1", other));
        (await otherClient.GetAsync(new Uri($"{url}/workouts", UriKind.Relative), Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "training.member_not_assigned");

        // The member switches to Elena: Marko loses access at once, Elena sees the full history.
        await TestData.ExecuteAsync(Admin, "UPDATE billing.trainer_assignments SET ends_at = now() - interval '1 minute' WHERE member_gym_user_id = $1", w.MemberGymUserId);
        await AssignAsync(w.Gym, other, w.MemberGymUserId);
        (await w.TrainerClient.GetAsync(new Uri($"{url}/workouts", UriKind.Relative), Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "training.member_not_assigned");
        (await otherClient.GetFromJsonAsync<JsonElement>($"{url}/workouts", Ct)).GetProperty("items").GetArrayLength().ShouldBe(1);

        // Members and desk staff have no trainer access at all.
        (await w.Member.GetAsync(new Uri($"{url}/workouts", UriKind.Relative), Ct)).ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");
    }

    [Fact]
    public async Task Starting_at_the_same_moment_opens_one_workout()
    {
        var w = await WorldAsync();
        var url = $"/api/v1/gyms/{w.Gym}/members/{w.MemberGymUserId}/workouts";

        var answers = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => i % 2 == 0
            ? w.Member.PostAsJsonAsync("/api/v1/me/workouts", new { gymId = w.Gym }, Ct)
            : w.TrainerClient.PostAsJsonAsync(url, new { }, Ct)));

        answers.ShouldAllBe(a => a.IsSuccessStatusCode);
        var ids = await Task.WhenAll(answers.Select(async a => Id(await a.Content.ReadFromJsonAsync<JsonElement>(Ct))));
        ids.Distinct().Count().ShouldBe(1);
        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM training.workouts WHERE user_id = $1", w.MemberUserId)).ShouldBe(1);
    }

    [Fact]
    public async Task Open_workouts_finish_at_the_end_of_their_day_and_deleted_accounts_take_their_training_with_them()
    {
        var w = await WorldAsync();
        var workout = await StartAsync(w.Member, w.Gym, HttpStatusCode.Created);
        await ExerciseAsync(w.Member, "/api/v1/me/exercises", "Plank");
        (await w.Member.PostAsJsonAsync("/api/v1/me/body-measurements", new { date = "2026-12-01", weightKg = 64.5m, bodyFatPercent = 21.5m }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Created);
        var weights = await w.Member.GetFromJsonAsync<JsonElement>("/api/v1/me/body-measurements", Ct);
        weights[0].GetProperty("weightKg").GetDecimal().ShouldBe(64.5m);
        weights[0].GetProperty("bodyFatPercent").GetDecimal().ShouldBe(21.5m);

        async Task RunJobAsync()
        {
            using var jobScope = fixture.Api.Services.CreateScope(); // each run is a fresh scope, as in Hangfire
            await jobScope.ServiceProvider.GetRequiredService<ITrainingApi>().FinishWorkoutsOfPastDaysAsync(Ct);
        }

        await RunJobAsync();
        (await TestData.ScalarAsync<bool>(Admin, "SELECT finished_at IS NULL FROM training.workouts WHERE id = $1", Id(workout))).ShouldBeTrue("today's workout stays open");
        await TestData.ExecuteAsync(Admin, "UPDATE training.workouts SET date = date - 1 WHERE id = $1", Id(workout));
        await RunJobAsync();
        (await TestData.ScalarAsync<bool>(Admin, "SELECT finished_at IS NOT NULL FROM training.workouts WHERE id = $1", Id(workout))).ShouldBeTrue("yesterday's is finished");

        using (var scope = fixture.Api.Services.CreateScope())
        {
            var handler = scope.ServiceProvider.GetServices<IDomainEventHandler<UserDeleted>>().Single(h => h.GetType().Name == "DeleteTrainingData");
            await handler.HandleAsync(new UserDeleted(w.MemberUserId, DateTimeOffset.UtcNow), Ct);
        }

        foreach (var table in new[] { "workouts", "exercises", "body_measurements" })
        {
            (await TestData.ScalarAsync<long>(Admin, $"SELECT count(*) FROM training.{table} WHERE user_id = $1", w.MemberUserId)).ShouldBe(0, table);
        }
    }

    [Theory]
    [InlineData(1, 100_000, 100.0)]
    [InlineData(8, 60_500, 76.6)]
    [InlineData(0, 100_000, 0.0)]
    public void The_one_rep_max_is_estimated_with_Epley(int reps, int grams, double expected) =>
        PersonalRecords.EstimatedOneRepMaxKg(reps, grams).ShouldBe((decimal)expected);

    private sealed record World(Guid Gym, HttpClient Member, Guid MemberUserId, Guid MemberGymUserId, HttpClient TrainerClient);

    private async Task<World> WorldAsync()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        await TestData.ExecuteAsync(Admin, "UPDATE tenancy.gyms SET default_time_zone = 'Europe/Skopje' WHERE id = $1", gym);
        var memberUser = await AccountAsync("Ana", "Petrovska");
        var member = await TestData.AddUserToGymAsync(Admin, gym, memberUser, "Active", null, "Member");
        var trainerUser = await AccountAsync("Marko", "Ilievski");
        var trainer = await TestData.AddUserToGymAsync(Admin, gym, trainerUser, "Active", null, "Trainer");
        await AssignAsync(gym, trainer, member);
        return new World(gym, fixture.Api.ClientFor(memberUser), memberUser, member, fixture.Api.ClientFor(trainerUser));
    }

    private Task AssignAsync(Guid gym, Guid trainer, Guid member) =>
        TestData.ExecuteAsync(
            Admin,
            """
            INSERT INTO billing.trainer_assignments (id, gym_id, trainer_gym_user_id, member_gym_user_id, type, starts_at, created_at, updated_at)
            VALUES (gen_random_uuid(), $1, $2, $3, 'Personal', now() - interval '1 day', now(), now())
            """,
            gym, trainer, member);

    private async Task<JsonElement> StartAsync(HttpClient client, Guid gym, HttpStatusCode expected)
    {
        var response = await client.PostAsJsonAsync("/api/v1/me/workouts", new { gymId = gym }, Ct);
        response.StatusCode.ShouldBe(expected, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private async Task<Guid> ExerciseAsync(HttpClient client, string url, string name)
    {
        var response = await client.PostAsJsonAsync(url, new { name }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return Id(await response.Content.ReadFromJsonAsync<JsonElement>(Ct));
    }

    private async Task<JsonElement> PostAsync(HttpClient client, string url, object body)
    {
        var response = await client.PostAsJsonAsync(url, body, Ct);
        response.IsSuccessStatusCode.ShouldBeTrue($"{url}: {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private async Task<List<string?>> Names(HttpClient client, string url) =>
        [.. (await client.GetFromJsonAsync<JsonElement>(url, Ct)).EnumerateArray().Select(e => e.GetProperty("name").GetString())];

    private static Guid Id(JsonElement element) => element.GetProperty("id").GetGuid();

    private async Task<Guid> AccountAsync(string first, string last)
    {
        var identity = fixture.Api.Services.CreateScope().ServiceProvider.GetRequiredService<IIdentityApi>();
        return (await identity.CreateConfirmedAccountAsync(new NewAccount(
            $"{first.ToLowerInvariant()}-{Guid.NewGuid():N}@example.com", "correct horse battery", first, last, "+38970111222", new DateOnly(1995, 4, 12),
            "Female", "mk", "Marko", "+38970999888"), Ct))!.Value;
    }
}
