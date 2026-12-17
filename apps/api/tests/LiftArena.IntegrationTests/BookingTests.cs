using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LiftArena.SharedKernel.Auditing;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.IntegrationTests;

/// <summary>#123 booking classes (window, plan, one atomic spot, idempotent, cancelling in time / late, gym cancels), #124 the waitlist, #125 attendance and no-shows.</summary>
public class BookingTests(DatabaseFixture fixture)
{
    private string Admin => fixture.AdminConnectionString;

    private HttpClient ClientFor(Guid userId) => fixture.Api.ClientFor(userId);

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_member_books_a_spot_paid_by_their_plan_and_gets_it_back_when_cancelling_in_time()
    {
        var w = await WorldAsync();
        var member = await w.MemberAsync();
        var session = await w.SessionAsync(TimeSpan.FromDays(2));

        var booked = await w.BookAsync(member, session, key: "same-tap");
        booked.StatusCode.ShouldBe(HttpStatusCode.Created, await booked.Content.ReadAsStringAsync(Ct));
        var booking = await booked.Content.ReadFromJsonAsync<JsonElement>(Ct);
        booking.GetProperty("memberPlanId").ValueKind.ShouldBe(JsonValueKind.String);
        (await w.BookAsync(member, session, key: "same-tap")).StatusCode.ShouldBe(HttpStatusCode.Created, "a retried tap is the same booking");
        (await w.BookAsync(member, session)).ShouldBeProblem(HttpStatusCode.Conflict, "scheduling.already_booked");
        (await BookedCountAsync(session)).ShouldBe(1);
        (await RemainingAsync(w, member)).ShouldBe(7, "8 a month, one used");
        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM scheduling.outbox_messages WHERE type = 'scheduling.class_booked' AND tenant_gym_id = $1", w.Gym)).ShouldBe(1);

        var cancelled = await member.Client.PostAsync(new Uri(w.Url($"bookings/{booking.GetProperty("id").GetGuid()}/cancel"), UriKind.Relative), null, Ct);
        (await cancelled.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("status").GetString().ShouldBe("Cancelled");
        (await BookedCountAsync(session)).ShouldBe(0);
        (await RemainingAsync(w, member)).ShouldBe(8, "cancelled in time: the class is back");

        (await w.BookAsync(member, session)).StatusCode.ShouldBe(HttpStatusCode.Created, "booking again after cancelling");
        var mine = await member.Client.GetFromJsonAsync<JsonElement>(w.Url("me/bookings"), Ct);
        mine.EnumerateArray().Select(b => b.GetProperty("status").GetString()).ShouldBe(["Cancelled", "Booked"], ignoreOrder: true);
        mine.EnumerateArray().First().GetProperty("className").GetString().ShouldBe("Spin");
    }

    [Fact]
    public async Task Cancelling_after_the_cutoff_keeps_the_class_used()
    {
        var w = await WorldAsync();
        var member = await w.MemberAsync();
        var session = await w.SessionAsync(TimeSpan.FromHours(5)); // cutoff 12 h before

        var booking = await (await w.BookAsync(member, session)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        var cancelled = await member.Client.PostAsync(new Uri(w.Url($"bookings/{booking.GetProperty("id").GetGuid()}/cancel"), UriKind.Relative), null, Ct);

        (await cancelled.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("status").GetString().ShouldBe("LateCancelled");
        (await RemainingAsync(w, member)).ShouldBe(7);
        (await BookedCountAsync(session)).ShouldBe(0, "the spot is free for someone else");
    }

    [Fact]
    public async Task Booking_needs_an_open_window_a_plan_and_no_block()
    {
        var w = await WorldAsync();
        var member = await w.MemberAsync();
        (await w.BookAsync(member, await w.SessionAsync(TimeSpan.FromDays(10)))).ShouldBeProblem(HttpStatusCode.Conflict, "scheduling.booking_not_open");
        (await w.BookAsync(member, await w.SessionAsync(TimeSpan.FromMinutes(20)))).ShouldBeProblem(HttpStatusCode.Conflict, "scheduling.booking_closed");

        var session = await w.SessionAsync(TimeSpan.FromDays(1));
        var noPlan = await w.MemberAsync(withPlan: false);
        var refused = await w.BookAsync(noPlan, session);
        refused.ShouldBeProblem(HttpStatusCode.Conflict, "scheduling.not_covered");
        (await refused.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("reason").GetString().ShouldBe("NoActiveMembership");

        await TestData.ExecuteAsync(Admin,
            "INSERT INTO scheduling.booking_restrictions (id, gym_id, gym_user_id, reason, starts_at, ends_at, created_at, updated_at) VALUES ($1, $2, $3, 'No-shows', now() - interval '1 day', now() + interval '6 days', now(), now())",
            Guid.CreateVersion7(), w.Gym, member.GymUserId);
        (await w.BookAsync(member, session)).ShouldBeProblem(HttpStatusCode.Conflict, "scheduling.booking_blocked");
        (await BookedCountAsync(session)).ShouldBe(0);
    }

    [Fact]
    public async Task Many_people_tapping_at_once_never_overbook_the_class()
    {
        var w = await WorldAsync();
        var session = await w.SessionAsync(TimeSpan.FromDays(2), capacity: 3);
        var members = new List<Member>();
        for (var i = 0; i < 8; i++)
        {
            members.Add(await w.MemberAsync());
        }

        var answers = await Task.WhenAll(members.Select(m => w.BookAsync(m, session)));

        answers.Count(a => a.StatusCode == HttpStatusCode.Created).ShouldBe(3);
        answers.Where(a => a.StatusCode != HttpStatusCode.Created).ShouldAllBe(a => a.StatusCode == HttpStatusCode.Conflict);
        (await BookedCountAsync(session)).ShouldBe(3);
        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM scheduling.class_bookings WHERE class_session_id = $1 AND status = 'Booked'", session)).ShouldBe(3);
        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM billing.entitlement_usages WHERE reference_type = 'ClassBooking' AND gym_id = $1", w.Gym))
            .ShouldBe(3, "only the bookings that got a spot used a class");
    }

    [Fact]
    public async Task When_the_gym_cancels_a_class_everyone_booked_gets_the_class_back()
    {
        var w = await WorldAsync();
        var (a, b) = (await w.MemberAsync(), await w.MemberAsync());
        var session = await w.SessionAsync(TimeSpan.FromHours(5));
        await w.BookAsync(a, session);
        await w.BookAsync(b, session);

        // The desk sees who booked; a member doesn't, and can't cancel someone else.
        var roster = await w.Desk.GetFromJsonAsync<JsonElement>(w.Url($"class-sessions/{session}/bookings"), Ct);
        roster.GetArrayLength().ShouldBe(2);
        (await a.Client.GetAsync(new Uri(w.Url($"class-sessions/{session}/bookings"), UriKind.Relative), Ct)).ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");
        var bsBooking = roster.EnumerateArray().Single(r => r.GetProperty("gymUserId").GetGuid() == b.GymUserId).GetProperty("bookingId").GetGuid();
        (await a.Client.PostAsync(new Uri(w.Url($"bookings/{bsBooking}/cancel"), UriKind.Relative), null, Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "scheduling.booking_not_found");

        (await w.Owner.PostAsJsonAsync(w.Url($"class-sessions/{session}/cancel"), new { reason = "Trainer ill" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await RemainingAsync(w, a)).ShouldBe(8, "even after the cutoff: the gym cancelled");
        (await RemainingAsync(w, b)).ShouldBe(8);
        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM scheduling.class_bookings WHERE class_session_id = $1 AND status = 'Cancelled'", session)).ShouldBe(2);
        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM scheduling.outbox_messages WHERE type = 'scheduling.class_cancelled' AND tenant_gym_id = $1", w.Gym)).ShouldBe(1);
    }

    [Fact]
    public async Task The_waitlist_is_for_full_classes_and_keeps_the_order()
    {
        var w = await WorldAsync();
        var session = await w.SessionAsync(TimeSpan.FromDays(2), capacity: 1);
        var (a, b, c) = (await w.MemberAsync(), await w.MemberAsync(), await w.MemberAsync());

        (await b.Client.PostAsync(new Uri(w.Url($"class-sessions/{session}/waitlist"), UriKind.Relative), null, Ct)).ShouldBeProblem(HttpStatusCode.Conflict, "scheduling.spots_free");
        await w.BookAsync(a, session);
        var first = await JoinAsync(w, b, session);
        first.GetProperty("position").GetInt32().ShouldBe(1);
        (await JoinAsync(w, c, session)).GetProperty("position").GetInt32().ShouldBe(2);
        (await b.Client.PostAsync(new Uri(w.Url($"class-sessions/{session}/waitlist"), UriKind.Relative), null, Ct)).ShouldBeProblem(HttpStatusCode.Conflict, "scheduling.already_waiting");
        (await a.Client.PostAsync(new Uri(w.Url($"class-sessions/{session}/waitlist"), UriKind.Relative), null, Ct)).ShouldBeProblem(HttpStatusCode.Conflict, "scheduling.already_booked");

        (await b.Client.DeleteAsync(new Uri(w.Url($"waitlist/{first.GetProperty("id").GetGuid()}"), UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await c.Client.GetFromJsonAsync<JsonElement>(w.Url("me/waitlist"), Ct)).EnumerateArray().Single().GetProperty("position").GetInt32().ShouldBe(1, "b left: c moves up");
    }

    [Fact]
    public async Task A_freed_spot_books_the_first_person_waiting_automatically()
    {
        var w = await WorldAsync();
        var session = await w.SessionAsync(TimeSpan.FromDays(2), capacity: 1);
        var (a, b, c) = (await w.MemberAsync(), await w.MemberAsync(), await w.MemberAsync());
        var booking = await (await w.BookAsync(a, session)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        await JoinAsync(w, b, session);
        await JoinAsync(w, c, session);

        await a.Client.PostAsync(new Uri(w.Url($"bookings/{booking.GetProperty("id").GetGuid()}/cancel"), UriKind.Relative), null, Ct);

        (await b.Client.GetFromJsonAsync<JsonElement>(w.Url("me/bookings"), Ct)).EnumerateArray().Single().GetProperty("status").GetString().ShouldBe("Booked");
        (await RemainingAsync(w, b)).ShouldBe(7, "booked and paid like any booking");
        (await BookedCountAsync(session)).ShouldBe(1);
        (await c.Client.GetFromJsonAsync<JsonElement>(w.Url("me/waitlist"), Ct)).EnumerateArray().Single().GetProperty("position").GetInt32().ShouldBe(1);
        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM scheduling.outbox_messages WHERE type = 'scheduling.waitlist_promoted' AND tenant_gym_id = $1", w.Gym)).ShouldBe(1);

        // More spots added by the gym go to the waitlist too.
        var current = await w.Owner.GetFromJsonAsync<JsonElement>(w.Url($"class-sessions/{session}"), Ct);
        await w.Owner.PutAsJsonAsync(w.Url($"class-sessions/{session}"), new { trainerGymUserId = current.GetProperty("trainerGymUserId").GetGuid(), capacity = 2 }, Ct);
        (await c.Client.GetFromJsonAsync<JsonElement>(w.Url("me/bookings"), Ct)).EnumerateArray().Single().GetProperty("status").GetString().ShouldBe("Booked");
    }

    [Fact]
    public async Task Close_to_the_class_the_first_to_claim_a_freed_spot_gets_it()
    {
        var w = await WorldAsync();
        var session = await w.SessionAsync(TimeSpan.FromHours(1), capacity: 1); // promotion cutoff: 2 h before
        var holder = await w.MemberAsync();
        var booking = await (await w.BookAsync(holder, session)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        var waiting = new List<(Member Member, Guid Entry)>();
        for (var i = 0; i < 5; i++)
        {
            var m = await w.MemberAsync();
            waiting.Add((m, (await JoinAsync(w, m, session)).GetProperty("id").GetGuid()));
        }

        await holder.Client.PostAsync(new Uri(w.Url($"bookings/{booking.GetProperty("id").GetGuid()}/cancel"), UriKind.Relative), null, Ct);
        (await BookedCountAsync(session)).ShouldBe(0, "nobody is booked automatically this close to the class");
        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM scheduling.outbox_messages WHERE type = 'scheduling.spot_open_to_claim' AND tenant_gym_id = $1", w.Gym)).ShouldBe(1);
        (await waiting[3].Member.Client.GetFromJsonAsync<JsonElement>(w.Url("me/waitlist"), Ct)).EnumerateArray().Single().GetProperty("canClaim").GetBoolean().ShouldBeTrue();

        var answers = await Task.WhenAll(waiting.Select(x => x.Member.Client.PostAsync(new Uri(w.Url($"waitlist/{x.Entry}/claim"), UriKind.Relative), null, Ct)));

        answers.Count(r => r.StatusCode == HttpStatusCode.OK).ShouldBe(1);
        answers.Where(r => r.StatusCode != HttpStatusCode.OK).ShouldAllBe(r => r.StatusCode == HttpStatusCode.Conflict);
        (await BookedCountAsync(session)).ShouldBe(1);
    }

    [Fact]
    public async Task The_classes_trainer_and_the_desk_mark_who_came_and_a_check_in_marks_it_too()
    {
        var w = await WorldAsync();
        var (a, b) = (await w.MemberAsync(), await w.MemberAsync());
        var session = await w.SessionAsync(TimeSpan.FromHours(3));
        var bookingA = (await (await w.BookAsync(a, session)).Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var bookingB = (await (await w.BookAsync(b, session)).Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        (await w.Trainer.PostAsJsonAsync(w.Url($"bookings/{bookingA}/attendance"), new { attended = true }, Ct)).ShouldBeProblem(HttpStatusCode.Conflict, "scheduling.attendance_not_open");
        await MoveSessionAsync(session, TimeSpan.FromMinutes(-10)); // the class started 10 minutes ago

        (await w.Trainer.GetFromJsonAsync<JsonElement>(w.Url($"class-sessions/{session}/bookings"), Ct)).GetArrayLength().ShouldBe(2, "the class's own trainer sees the roster");
        var otherTrainer = ClientFor((await TestData.AddPersonAsync(Admin, w.Gym, roles: ["Trainer"])).UserId);
        (await otherTrainer.GetAsync(new Uri(w.Url($"class-sessions/{session}/bookings"), UriKind.Relative), Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "scheduling.session_not_found");
        (await a.Client.PostAsJsonAsync(w.Url($"bookings/{bookingA}/attendance"), new { attended = true }, Ct)).ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");

        var marked = await w.Trainer.PostAsJsonAsync(w.Url($"bookings/{bookingA}/attendance"), new { attended = false }, Ct);
        (await marked.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("status").GetString().ShouldBe("NoShow");
        (await w.Desk.PostAsJsonAsync(w.Url($"bookings/{bookingA}/attendance"), new { attended = true }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK, "corrected at the desk");

        // B checks in at the gym 10 minutes into the class: the booking becomes Attended.
        using (var scope = fixture.Api.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<LiftArena.SharedKernel.Tenancy.TenantContext>().SelectGym(w.Gym);
            var handler = scope.ServiceProvider.GetRequiredService<LiftArena.SharedKernel.Messaging.IDomainEventHandler<LiftArena.CheckIn.Contracts.CheckedIn>>();
            await handler.HandleAsync(new LiftArena.CheckIn.Contracts.CheckedIn(Guid.CreateVersion7(), w.Gym, w.Location, b.GymUserId, DateTimeOffset.UtcNow), Ct);
        }

        (await TestData.ScalarAsync<string>(Admin, "SELECT status FROM scheduling.class_bookings WHERE id = $1", bookingB)).ShouldBe("Attended");
    }

    [Fact]
    public async Task Three_no_shows_block_booking_until_the_desk_lifts_it()
    {
        var w = await WorldAsync();
        var member = await w.MemberAsync();
        var sessions = new List<Guid>();
        for (var i = 0; i < 3; i++)
        {
            var session = await w.SessionAsync(TimeSpan.FromDays(1));
            await w.BookAsync(member, session);
            sessions.Add(session);
        }

        foreach (var session in sessions)
        {
            await MoveSessionAsync(session, TimeSpan.FromHours(-2)); // over: started 2 h ago
        }

        var scheduling = fixture.Api.Services.CreateScope().ServiceProvider.GetRequiredService<LiftArena.Scheduling.Contracts.ISchedulingApi>();
        await scheduling.CloseFinishedSessionsAsync(Ct);
        await scheduling.CloseFinishedSessionsAsync(Ct); // twice: still one block

        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM scheduling.class_bookings WHERE gym_user_id = $1 AND status = 'NoShow'", member.GymUserId)).ShouldBe(3);
        var next = await w.SessionAsync(TimeSpan.FromDays(2));
        var refused = await w.BookAsync(member, next);
        refused.ShouldBeProblem(HttpStatusCode.Conflict, "scheduling.booking_blocked");
        (await refused.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("until").GetDateTimeOffset().ShouldBeGreaterThan(DateTimeOffset.UtcNow.AddDays(6));
        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM scheduling.outbox_messages WHERE type = 'scheduling.member_blocked' AND tenant_gym_id = $1", w.Gym)).ShouldBe(1);

        var restrictions = await w.Desk.GetFromJsonAsync<JsonElement>(w.Url($"members/{member.GymUserId}/restrictions"), Ct);
        var restriction = restrictions.EnumerateArray().Single();
        restriction.GetProperty("active").GetBoolean().ShouldBeTrue();
        (await w.Desk.PostAsJsonAsync(w.Url($"restrictions/{restriction.GetProperty("id").GetGuid()}/lift"), new { reason = " " }, Ct)).ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");
        var lifted = await w.Desk.PostAsJsonAsync(w.Url($"restrictions/{restriction.GetProperty("id").GetGuid()}/lift"), new { reason = "Was ill, brought a note" }, Ct);
        (await lifted.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("liftReason").GetString().ShouldBe("Was ill, brought a note");
        var liftEntry = await AuditTrail.SingleAsync(Admin, w.Gym, AuditActions.BookingBlockLifted);
        liftEntry.Reason.ShouldBe("Was ill, brought a note");
        liftEntry.SubjectGymUserId.ShouldBe(member.GymUserId);

        (await w.BookAsync(member, next)).StatusCode.ShouldBe(HttpStatusCode.Created, "booking works again; the old no-shows don't block again");
        (await member.Client.GetAsync(new Uri(w.Url($"members/{member.GymUserId}/restrictions"), UriKind.Relative), Ct)).ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");
    }

    [Fact]
    public async Task Classes_below_their_minimum_are_cancelled_at_decision_time_unless_someone_runs_them_anyway()
    {
        var w = await WorldAsync(); // MinGroupDecisionHours: 3 (default)
        var (ana, bojan, sara) = (await w.MemberAsync(), await w.MemberAsync(), await w.MemberAsync());
        var tooFew = await w.SessionAsync(TimeSpan.FromHours(2), minParticipants: 2);
        var enough = await w.SessionAsync(TimeSpan.FromHours(2), minParticipants: 2);
        var keep = await w.SessionAsync(TimeSpan.FromHours(2), minParticipants: 3);
        var later = await w.SessionAsync(TimeSpan.FromHours(5), minParticipants: 2);
        (await w.BookAsync(ana, tooFew)).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await w.BookAsync(ana, enough)).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await w.BookAsync(bojan, enough)).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await w.BookAsync(sara, keep)).StatusCode.ShouldBe(HttpStatusCode.Created);

        (await sara.Client.PostAsync(new Uri(w.Url($"class-sessions/{keep}/run-anyway"), UriKind.Relative), null, Ct))
            .ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden"); // members can't decide
        var kept = await w.Trainer.PostAsync(new Uri(w.Url($"class-sessions/{keep}/run-anyway"), UriKind.Relative), null, Ct);
        (await kept.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("runAnyway").GetBoolean().ShouldBeTrue("the class's own trainer can keep it");

        var scheduling = fixture.Api.Services.CreateScope().ServiceProvider.GetRequiredService<LiftArena.Scheduling.Contracts.ISchedulingApi>();
        await scheduling.CheckMinimumGroupSizesAsync(Ct);
        await scheduling.CheckMinimumGroupSizesAsync(Ct); // runs once per class

        async Task<JsonElement> Get(Guid id) => await w.Owner.GetFromJsonAsync<JsonElement>(w.Url($"class-sessions/{id}"), Ct);
        var cancelled = await Get(tooFew);
        cancelled.GetProperty("status").GetString().ShouldBe("Cancelled");
        cancelled.GetProperty("cancellationReason").GetString().ShouldBe("MinimumNotReached");
        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM scheduling.class_bookings WHERE class_session_id = $1 AND status = 'Cancelled'", tooFew)).ShouldBe(1);
        (await TestData.ScalarAsync<long>(Admin,
            "SELECT coalesce(sum(u.delta), 0) FROM billing.entitlement_usages u JOIN scheduling.class_bookings b ON b.id = u.reference_id WHERE b.class_session_id = $1", tooFew))
            .ShouldBe(0, "the class is given back");
        (await Get(enough)).GetProperty("status").GetString().ShouldBe("Scheduled", "at the minimum it runs");
        (await Get(keep)).GetProperty("status").GetString().ShouldBe("Scheduled", "run anyway");
        (await Get(keep)).GetProperty("minCheckedAt").ValueKind.ShouldBe(JsonValueKind.String);
        (await Get(later)).GetProperty("minCheckedAt").ValueKind.ShouldBe(JsonValueKind.Null, "not decision time yet");
        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM scheduling.outbox_messages WHERE type = 'scheduling.minimum_group_checked' AND tenant_gym_id = $1", w.Gym))
            .ShouldBe(3, "the trainer hears about every checked class, once");
        (await w.Trainer.PostAsync(new Uri(w.Url($"class-sessions/{tooFew}/run-anyway"), UriKind.Relative), null, Ct))
            .ShouldBeProblem(HttpStatusCode.Conflict, "scheduling.session_closed");
    }

    [Fact]
    public async Task Booked_members_are_reminded_once_two_hours_before()
    {
        var w = await WorldAsync();
        var (ana, bojan) = (await w.MemberAsync(), await w.MemberAsync());
        var soon = await w.SessionAsync(TimeSpan.FromMinutes(90));
        var later = await w.SessionAsync(TimeSpan.FromHours(5));
        (await w.BookAsync(ana, soon)).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await w.BookAsync(bojan, later)).StatusCode.ShouldBe(HttpStatusCode.Created);

        var scheduling = fixture.Api.Services.CreateScope().ServiceProvider.GetRequiredService<LiftArena.Scheduling.Contracts.ISchedulingApi>();
        await scheduling.SendRemindersAsync(Ct);
        await scheduling.SendRemindersAsync(Ct); // runs every 15 minutes: still one

        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM scheduling.outbox_messages WHERE type = 'scheduling.class_starting_soon' AND tenant_gym_id = $1", w.Gym))
            .ShouldBe(1, "only the class within 2 hours, once");
        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM scheduling.class_bookings WHERE class_session_id = $1 AND reminded_at IS NOT NULL", soon)).ShouldBe(1);
    }

    private Task MoveSessionAsync(Guid session, TimeSpan startFromNow) =>
        TestData.ExecuteAsync(Admin,
            "UPDATE scheduling.class_sessions SET starts_at = now() + $2, ends_at = now() + $2 + interval '45 minutes' WHERE id = $1", session, startFromNow);

    private async Task<JsonElement> JoinAsync(World w, Member member, Guid session)
    {
        var response = await member.Client.PostAsync(new Uri(w.Url($"class-sessions/{session}/waitlist"), UriKind.Relative), null, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private async Task<int> BookedCountAsync(Guid session) =>
        await TestData.ScalarAsync<int>(Admin, "SELECT booked_count FROM scheduling.class_sessions WHERE id = $1", session);

    private async Task<int> RemainingAsync(World w, Member member) =>
        (await member.Client.GetFromJsonAsync<JsonElement>(w.Url("me/plans"), Ct)).EnumerateArray().Single()
            .GetProperty("allowances").EnumerateArray().Single().GetProperty("remaining").GetInt32();

    private sealed record Member(Guid GymUserId, HttpClient Client);

    private sealed class World(BookingTests t, Guid gym, HttpClient owner, HttpClient desk, Guid space, Guid classType, Guid trainer, Guid offer, HttpClient trainerClient)
    {
        public Guid Gym => gym;

        public HttpClient Owner => owner;

        public HttpClient Desk => desk;

        public HttpClient Trainer => trainerClient;

        public string Url(string path) => $"/api/v1/gyms/{gym}/{path}";

        public async Task<Member> MemberAsync(bool withPlan = true)
        {
            var person = await TestData.AddPersonAsync(t.Admin, gym, roles: ["Member"]);
            if (withPlan)
            {
                var sale = new HttpRequestMessage(HttpMethod.Post, Url($"members/{person.GymUserId}/plans")) { Content = JsonContent.Create(new { planId = offer, method = "Cash" }) };
                sale.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
                var sold = await desk.SendAsync(sale, t.Ct);
                sold.StatusCode.ShouldBe(HttpStatusCode.Created, await sold.Content.ReadAsStringAsync(t.Ct));
            }

            return new Member(person.GymUserId, t.ClientFor(person.UserId));
        }

        public async Task<Guid> SessionAsync(TimeSpan fromNow, int capacity = 12, int? minParticipants = null)
        {
            var response = await owner.PostAsJsonAsync(Url("class-sessions"), new
            {
                classTypeId = classType, spaceId = space, trainerGymUserId = trainer, startsAt = DateTimeOffset.UtcNow.Add(fromNow), durationMinutes = 45, capacity,
                minParticipants,
            }, t.Ct);
            response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(t.Ct));
            space = await NextSpaceAsync(); // one-offs at overlapping times need their own space
            return (await response.Content.ReadFromJsonAsync<JsonElement>(t.Ct)).GetProperty("id").GetGuid();
        }

        public Guid Location => _location;

        public Task<HttpResponseMessage> BookAsync(Member member, Guid session, string? key = null)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, Url($"class-sessions/{session}/bookings"));
            request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
            return member.Client.SendAsync(request, t.Ct);
        }

        private Guid _location;

        public World WithLocation(Guid location)
        {
            _location = location;
            return this;
        }

        private async Task<Guid> NextSpaceAsync()
        {
            var response = await owner.PostAsJsonAsync(Url($"locations/{_location}/spaces"), new { name = $"Room {Guid.NewGuid():N}"[..20], capacity = 40 }, t.Ct);
            return (await response.Content.ReadFromJsonAsync<JsonElement>(t.Ct)).GetProperty("id").GetGuid();
        }
    }

    private async Task<World> WorldAsync()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var location = Guid.CreateVersion7();
        await TestData.ExecuteAsync(Admin,
            "INSERT INTO tenancy.locations (id, gym_id, name, time_zone, is_active, created_at, updated_at) VALUES ($1, $2, 'Centar', 'Europe/Skopje', true, now(), now())", location, gym);
        var owner = fixture.Api.ClientFor((await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"])).UserId);
        var desk = fixture.Api.ClientFor((await TestData.AddPersonAsync(Admin, gym, roles: ["FrontDesk"])).UserId);
        await TestData.ExecuteAsync(Admin, "INSERT INTO tenancy.staff_locations (gym_user_id, gym_id, location_id, created_at, updated_at) SELECT id, gym_id, $2, now(), now() FROM tenancy.gym_users WHERE gym_id = $1 AND id IN (SELECT gym_user_id FROM tenancy.gym_user_roles WHERE role = 'FrontDesk')", gym, location);
        var trainer = await TestData.AddPersonAsync(Admin, gym, roles: ["Trainer"]);
        var service = await IdAsync(owner, $"/api/v1/gyms/{gym}/services", new { name = "Group classes", kind = "Class" });
        var classType = await IdAsync(owner, $"/api/v1/gyms/{gym}/class-types", new { name = "Spin", serviceId = service, color = "#3B82F6", defaultDurationMinutes = 45, defaultCapacity = 12 });
        var space = await IdAsync(owner, $"/api/v1/gyms/{gym}/locations/{location}/spaces", new { name = "Studio A", capacity = 40 });
        var offer = await IdAsync(owner, $"/api/v1/gyms/{gym}/plans", new
        {
            name = "Classes 8", price = new { amount = 200000, currency = "MKD" }, billingType = "Recurring", interval = "Month", locationAccess = "AllLocations",
            minimumCommitmentMonths = 0, maxFreezeDaysPerYear = 0,
            entitlements = new[] { new { serviceId = service, allowanceType = "PerPeriod", quantity = 8, period = "Month" } },
        });
        return new World(this, gym, owner, desk, space, classType, trainer.GymUserId, offer, fixture.Api.ClientFor(trainer.UserId)).WithLocation(location);
    }

    private async Task<Guid> IdAsync(HttpClient client, string url, object body)
    {
        var response = await client.PostAsJsonAsync(url, body, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }
}
