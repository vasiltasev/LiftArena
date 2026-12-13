using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LiftArena.Scheduling.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace LiftArena.IntegrationTests;

/// <summary>#122: class schedules → sessions 4 weeks ahead, single-session changes, and one class per space at a time.</summary>
public class ClassScheduleTests(DatabaseFixture fixture)
{
    private static readonly TimeZoneInfo Skopje = TimeZoneInfo.FindSystemTimeZoneById("Europe/Skopje");

    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_schedule_creates_four_weeks_of_sessions_at_the_local_time_and_the_daily_job_adds_no_duplicates()
    {
        var w = await WorldAsync();
        var created = await w.Owner.PostAsJsonAsync(w.Url("class-schedules"), w.Schedule(["Monday", "Wednesday", "Friday"], "18:00"), Ct);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        created.Headers.ETag.ShouldNotBeNull();

        var sessions = await SessionsAsync(w);
        sessions.Count.ShouldBeInRange(11, 13, "3 a week for 4 weeks (+/- today's and day 28's)");
        sessions.ShouldAllBe(s => TimeZoneInfo.ConvertTime(s.GetProperty("startsAt").GetDateTimeOffset(), Skopje).TimeOfDay == new TimeSpan(18, 0, 0));
        sessions.ShouldAllBe(s => s.GetProperty("capacity").GetInt32() == 12 && s.GetProperty("status").GetString() == "Scheduled");

        var scheduling = fixture.Api.Services.CreateScope().ServiceProvider.GetRequiredService<ISchedulingApi>();
        await scheduling.CreateUpcomingSessionsAsync(Ct);
        await scheduling.CreateUpcomingSessionsAsync(Ct);
        (await SessionsAsync(w)).Count.ShouldBe(sessions.Count, "the job runs any number of times");

        // Sessions removed by hand (a gap) are filled again by the job.
        await TestData.ExecuteAsync(Admin, "DELETE FROM scheduling.class_sessions WHERE id = $1", sessions[^1].GetProperty("id").GetGuid());
        await scheduling.CreateUpcomingSessionsAsync(Ct);
        (await SessionsAsync(w)).Count.ShouldBe(sessions.Count);
    }

    [Fact]
    public async Task Two_classes_never_share_a_space_at_the_same_time()
    {
        var w = await WorldAsync();
        (await w.Owner.PostAsJsonAsync(w.Url("class-schedules"), w.Schedule(["Monday"], "18:00"), Ct)).StatusCode.ShouldBe(HttpStatusCode.Created);

        var clash = await w.Owner.PostAsJsonAsync(w.Url("class-schedules"), w.Schedule(["Monday"], "18:30"), Ct);
        clash.ShouldBeProblem(HttpStatusCode.Conflict, "scheduling.space_taken");
        (await clash.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("at").GetDateTimeOffset().DayOfWeek.ShouldBe(DayOfWeek.Monday);
        (await w.Owner.PostAsJsonAsync(w.Url("class-schedules"), w.Schedule(["Monday"], "18:45"), Ct)).StatusCode.ShouldBe(HttpStatusCode.Created, "starts as the other ends");
        (await w.Owner.PostAsJsonAsync(w.Url("class-schedules"), w.Schedule(["Monday"], "18:30", space: w.OtherSpace), Ct)).StatusCode.ShouldBe(HttpStatusCode.Created);

        // A one-off on top of a session: refused until that session is cancelled.
        var monday = (await SessionsAsync(w)).First(s => s.GetProperty("spaceId").GetGuid() == w.Space);
        var oneOff = new { classTypeId = w.ClassType, spaceId = w.Space, trainerGymUserId = w.Trainer, startsAt = monday.GetProperty("startsAt").GetDateTimeOffset().AddMinutes(10), durationMinutes = 30, capacity = 10 };
        (await w.Owner.PostAsJsonAsync(w.Url("class-sessions"), oneOff, Ct)).ShouldBeProblem(HttpStatusCode.Conflict, "scheduling.space_taken");
        (await w.Owner.PostAsJsonAsync(w.Url($"class-sessions/{monday.GetProperty("id").GetGuid()}/cancel"), new { reason = "Trainer ill" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await w.Owner.PostAsJsonAsync(w.Url("class-sessions"), oneOff, Ct)).StatusCode.ShouldBe(HttpStatusCode.Created);

        // The database itself refuses an overlap, whatever the code does.
        var start = monday.GetProperty("startsAt").GetDateTimeOffset().AddDays(7);
        var raw = () => TestData.ExecuteAsync(Admin,
            """
            INSERT INTO scheduling.class_sessions (id, gym_id, location_id, class_type_id, space_id, trainer_gym_user_id, starts_at, ends_at, capacity,
                booked_count, status, is_edited, created_at, updated_at)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, 5, 0, 'Scheduled', true, now(), now())
            """, Guid.CreateVersion7(), w.Gym, w.Location, w.ClassType, w.Space, w.Trainer, start.AddMinutes(5), start.AddMinutes(20));
        (await Should.ThrowAsync<PostgresException>(raw)).SqlState.ShouldBe("23P01");
    }

    [Fact]
    public async Task A_single_session_can_be_changed_and_keeps_its_change_when_the_schedule_moves()
    {
        var w = await WorldAsync();
        var created = await w.Owner.PostAsJsonAsync(w.Url("class-schedules"), w.Schedule(["Tuesday", "Thursday"], "07:00"), Ct);
        var schedule = await created.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var id = schedule.GetProperty("id").GetGuid();
        var first = (await SessionsAsync(w))[0];
        var one = await w.Owner.GetFromJsonAsync<JsonElement>(w.Url($"class-sessions/{first.GetProperty("id").GetGuid()}"), Ct);
        one.GetProperty("startsAt").GetDateTimeOffset().ShouldBe(first.GetProperty("startsAt").GetDateTimeOffset());
        (await w.Owner.GetAsync(new Uri(w.Url($"class-sessions/{Guid.CreateVersion7()}"), UriKind.Relative), Ct))
            .ShouldBeProblem(HttpStatusCode.NotFound, "scheduling.session_not_found");

        var edited = await w.Owner.PutAsJsonAsync(w.Url($"class-sessions/{first.GetProperty("id").GetGuid()}"), new { trainerGymUserId = w.Substitute, capacity = 8 }, Ct);
        edited.StatusCode.ShouldBe(HttpStatusCode.OK, await edited.Content.ReadAsStringAsync(Ct));
        (await w.Owner.PutAsJsonAsync(w.Url($"class-sessions/{first.GetProperty("id").GetGuid()}"), new { trainerGymUserId = w.Trainer, capacity = 30 }, Ct))
            .ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed"); // more than the space holds

        // Move the class to 08:00; the stale ETag is refused, then the current one works.
        var moved = w.Schedule(["Tuesday", "Thursday"], "08:00");
        (await PutAsync(w.Owner, w.Url($"class-schedules/{id}"), moved, null)).ShouldBeProblem(HttpStatusCode.PreconditionRequired, "common.precondition_required");
        (await PutAsync(w.Owner, w.Url($"class-schedules/{id}"), moved, "\"1\"")).ShouldBeProblem(HttpStatusCode.PreconditionFailed, "common.precondition_failed");
        var saved = await PutAsync(w.Owner, w.Url($"class-schedules/{id}"), moved, created.Headers.ETag!.Tag);
        saved.StatusCode.ShouldBe(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(Ct));

        var after = await SessionsAsync(w);
        var kept = after.Single(s => s.GetProperty("isEdited").GetBoolean());
        kept.GetProperty("id").GetGuid().ShouldBe(first.GetProperty("id").GetGuid(), "the edited session stays as it was");
        kept.GetProperty("trainerGymUserId").GetGuid().ShouldBe(w.Substitute);
        after.Where(s => !s.GetProperty("isEdited").GetBoolean())
            .ShouldAllBe(s => TimeZoneInfo.ConvertTime(s.GetProperty("startsAt").GetDateTimeOffset(), Skopje).Hour == 8);

        // Ending the schedule removes its future sessions (none booked yet).
        (await w.Owner.DeleteAsync(new Uri(w.Url($"class-schedules/{id}"), UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await SessionsAsync(w)).Count.ShouldBe(0);
        (await w.Owner.GetFromJsonAsync<JsonElement>(w.Url("class-schedules"), Ct)).GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task Schedules_check_their_parts_and_who_may_change_them()
    {
        var w = await WorldAsync();
        async Task Refused(object body, string code)
        {
            var response = await w.Owner.PostAsJsonAsync(w.Url("class-schedules"), body, Ct);
            response.ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");
            (await response.Content.ReadAsStringAsync(Ct)).ShouldContain(code);
        }

        await Refused(w.Schedule(["Monday"], "18:00", capacity: 13), "scheduling.capacity_over_space");
        await Refused(w.Schedule(["Monday"], "18:00", trainer: w.Desk.GymUserId), "scheduling.trainer_invalid");
        await Refused(w.Schedule([], "18:00"), "scheduling.days_invalid");
        await Refused(w.Schedule(["Monday"], "6pm"), "scheduling.availability_time_invalid");

        // A manager at another location can't; members and the desk read the sessions but don't change them.
        var otherLocation = await LocationAsync(w.Gym);
        var manager = await TestData.AddPersonAsync(Admin, w.Gym, roles: ["Manager"]);
        await TestData.AssignLocationAsync(Admin, w.Gym, manager.GymUserId, otherLocation);
        (await Client(manager.UserId).PostAsJsonAsync(w.Url("class-schedules"), w.Schedule(["Monday"], "18:00"), Ct)).ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");
        (await w.Owner.PostAsJsonAsync(w.Url("class-schedules"), w.Schedule(["Monday"], "18:00"), Ct)).StatusCode.ShouldBe(HttpStatusCode.Created);
        var member = Client((await TestData.AddPersonAsync(Admin, w.Gym, roles: ["Member"])).UserId);
        (await SessionsAsync(w, member)).Count.ShouldBeGreaterThan(0);
        (await member.PostAsJsonAsync(w.Url("class-schedules"), w.Schedule(["Monday"], "20:00"), Ct)).ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");
        (await member.GetAsync(new Uri(w.Url($"class-sessions?from={Iso(DateTimeOffset.UtcNow)}&to={Iso(DateTimeOffset.UtcNow.AddDays(60))}"), UriKind.Relative), Ct))
            .ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed"); // more than 42 days at once
    }

    private sealed record World(
        Guid Gym, Guid Location, Guid Space, Guid OtherSpace, Guid ClassType, Guid Trainer, Guid Substitute, TestData.Member Desk, HttpClient Owner)
    {
        public string Url(string path) => $"/api/v1/gyms/{Gym}/{path}";

        public object Schedule(string[] days, string start, Guid? space = null, int capacity = 12, Guid? trainer = null) => new
        {
            classTypeId = ClassType, spaceId = space ?? Space, trainerGymUserId = trainer ?? Trainer, daysOfWeek = days, startTimeLocal = start,
            durationMinutes = 45, capacity, validFrom = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)),
        };
    }

    private async Task<World> WorldAsync()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var location = await LocationAsync(gym);
        var owner = Client((await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"])).UserId);
        var trainer = await TestData.AddPersonAsync(Admin, gym, roles: ["Trainer"]);
        var substitute = await TestData.AddPersonAsync(Admin, gym, roles: ["Trainer"]);
        var desk = await TestData.AddPersonAsync(Admin, gym, roles: ["FrontDesk"]);
        var service = await PostIdAsync(owner, $"/api/v1/gyms/{gym}/services", new { name = "Group classes", kind = "Class" });
        var classType = await PostIdAsync(owner, $"/api/v1/gyms/{gym}/class-types", new { name = "Spin", serviceId = service, color = "#3B82F6", defaultDurationMinutes = 45, defaultCapacity = 12 });
        var space = await PostIdAsync(owner, $"/api/v1/gyms/{gym}/locations/{location}/spaces", new { name = "Studio A", capacity = 12 });
        var other = await PostIdAsync(owner, $"/api/v1/gyms/{gym}/locations/{location}/spaces", new { name = "Studio B", capacity = 12 });
        return new World(gym, location, space, other, classType, trainer.GymUserId, substitute.GymUserId, desk, owner);
    }

    private async Task<List<JsonElement>> SessionsAsync(World w, HttpClient? client = null)
    {
        var url = w.Url($"class-sessions?from={Iso(DateTimeOffset.UtcNow.AddDays(-1))}&to={Iso(DateTimeOffset.UtcNow.AddDays(35))}");
        return [.. (await (client ?? w.Owner).GetFromJsonAsync<JsonElement>(url, Ct)).EnumerateArray().Where(s => s.GetProperty("status").GetString() == "Scheduled")];
    }

    private static string Iso(DateTimeOffset at) => Uri.EscapeDataString(at.ToString("O"));

    private async Task<Guid> LocationAsync(Guid gym)
    {
        var id = Guid.CreateVersion7();
        await TestData.ExecuteAsync(Admin,
            "INSERT INTO tenancy.locations (id, gym_id, name, time_zone, is_active, created_at, updated_at) VALUES ($1, $2, 'Centar', 'Europe/Skopje', true, now(), now())", id, gym);
        return id;
    }

    private HttpClient Client(Guid userId) => fixture.Api.ClientFor(userId);

    private async Task<Guid> PostIdAsync(HttpClient client, string url, object body)
    {
        var response = await client.PostAsJsonAsync(url, body, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> PutAsync(HttpClient client, string url, object body, string? ifMatch)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, url) { Content = JsonContent.Create(body) };
        if (ifMatch is not null)
        {
            request.Headers.IfMatch.Add(EntityTagHeaderValue.Parse(ifMatch));
        }

        return client.SendAsync(request, Ct);
    }
}
