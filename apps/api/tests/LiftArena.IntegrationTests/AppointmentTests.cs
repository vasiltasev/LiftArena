using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.IntegrationTests;

/// <summary>#126 appointments: calculated slots, instant booking and requests, approve / decline / expire, one provider at a time.</summary>
public class AppointmentTests(DatabaseFixture fixture)
{
    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient ClientFor(Guid userId) => fixture.Api.ClientFor(userId);

    private static readonly string Tomorrow = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1)).ToString("yyyy-MM-dd");

    [Fact]
    public async Task Members_book_free_slots_instantly_and_get_the_session_back_when_cancelling_in_time()
    {
        var w = await WorldAsync();
        var (ana, bojan) = (await w.MemberAsync(), await w.MemberAsync());
        (await ana.Client.GetFromJsonAsync<JsonElement>(w.Url("appointment-services"), Ct)).EnumerateArray().Select(x => x.GetProperty("name").GetString())
            .ShouldBe(["Massage", "Personal training"], "what members can book");
        var slots = await w.SlotsAsync(ana, w.Massage);
        slots.Count.ShouldBe(12, "08:00–20:00 in 60-minute pieces");
        // Tomorrow's last slot: always more than the 12-hour free-cancellation limit away, whatever time the test runs.
        var first = slots[^1];

        var booked = await w.BookAsync(ana, w.Massage, first);
        booked.StatusCode.ShouldBe(HttpStatusCode.Created, await booked.Content.ReadAsStringAsync(Ct));
        var appointment = await booked.Content.ReadFromJsonAsync<JsonElement>(Ct);
        appointment.GetProperty("status").GetString().ShouldBe("Confirmed", "massage needs no approval");
        appointment.GetProperty("providerGymUserId").GetGuid().ShouldBe(w.ProviderId);
        (await w.SlotsAsync(ana, w.Massage)).ShouldNotContain(first, "a booked time isn't offered again");
        (await w.BookAsync(bojan, w.Massage, first)).ShouldBeProblem(HttpStatusCode.Conflict, "scheduling.slot_unavailable");
        (await w.BookAsync(bojan, w.Massage, first.AddMinutes(10))).ShouldBeProblem(HttpStatusCode.Conflict, "scheduling.slot_unavailable");
        (await w.BookAsync(w.ProviderAsMember, w.Massage, slots[3])).ShouldBeProblem(HttpStatusCode.Conflict, "scheduling.own_appointment");
        (await UsesAsync(appointment)).ShouldBe(1);

        var id = appointment.GetProperty("id").GetGuid();
        (await bojan.Client.PostAsJsonAsync(w.Url($"appointments/{id}/cancel"), new { }, Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "scheduling.appointment_not_found");
        var cancelled = await ana.Client.PostAsJsonAsync(w.Url($"appointments/{id}/cancel"), new { }, Ct);
        (await cancelled.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("status").GetString().ShouldBe("Cancelled");
        (await UsesAsync(appointment)).ShouldBe(0, "cancelled in time: the session goes back");
        (await w.SlotsAsync(ana, w.Massage)).ShouldContain(first, "the time is free again");
        (await ana.Client.GetFromJsonAsync<JsonElement>(w.Url("me/appointments"), Ct)).GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task Requests_are_approved_declined_or_expire_and_only_the_provider_answers()
    {
        var w = await WorldAsync();
        var (ana, bojan, sara) = (await w.MemberAsync(), await w.MemberAsync(), await w.MemberAsync());
        var slots = await w.SlotsAsync(ana, w.Pt);

        var request = await (await w.BookAsync(ana, w.Pt, slots[0])).Content.ReadFromJsonAsync<JsonElement>(Ct);
        request.GetProperty("status").GetString().ShouldBe("Requested");
        request.GetProperty("respondBy").GetDateTimeOffset().ShouldBeLessThanOrEqualTo(slots[0]);
        (await w.SlotsAsync(bojan, w.Pt)).ShouldNotContain(slots[0], "a request holds the time");
        var id = request.GetProperty("id").GetGuid();
        (await w.Owner.PostAsync(new Uri(w.Url($"appointments/{id}/approve"), UriKind.Relative), null, Ct))
            .ShouldBeProblem(HttpStatusCode.NotFound, "scheduling.appointment_not_found"); // the provider answers
        var approved = await w.Provider.PostAsync(new Uri(w.Url($"appointments/{id}/approve"), UriKind.Relative), null, Ct);
        (await approved.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("status").GetString().ShouldBe("Confirmed");

        var declined = await (await w.BookAsync(bojan, w.Pt, slots[1])).Content.ReadFromJsonAsync<JsonElement>(Ct);
        var answer = await w.Provider.PostAsJsonAsync(w.Url($"appointments/{declined.GetProperty("id").GetGuid()}/decline"), new { reason = "Away that day" }, Ct);
        (await answer.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("status").GetString().ShouldBe("Declined");
        (await UsesAsync(declined)).ShouldBe(0);

        var unanswered = await (await w.BookAsync(sara, w.Pt, slots[2])).Content.ReadFromJsonAsync<JsonElement>(Ct);
        await TestData.ExecuteAsync(Admin, "UPDATE scheduling.appointments SET respond_by = now() - interval '1 minute' WHERE id = $1", unanswered.GetProperty("id").GetGuid());
        var scheduling = fixture.Api.Services.CreateScope().ServiceProvider.GetRequiredService<LiftArena.Scheduling.Contracts.ISchedulingApi>();
        await scheduling.ExpireAppointmentRequestsAsync(Ct);
        await scheduling.ExpireAppointmentRequestsAsync(Ct);
        (await TestData.ScalarAsync<string>(Admin, "SELECT status FROM scheduling.appointments WHERE id = $1", unanswered.GetProperty("id").GetGuid())).ShouldBe("Expired");
        (await UsesAsync(unanswered)).ShouldBe(0);
        (await w.Provider.PostAsync(new Uri(w.Url($"appointments/{unanswered.GetProperty("id").GetGuid()}/approve"), UriKind.Relative), null, Ct))
            .ShouldBeProblem(HttpStatusCode.Conflict, "scheduling.appointment_not_active");

        var mine = await w.Provider.GetFromJsonAsync<JsonElement>(w.Url($"appointments?providerGymUserId={w.ProviderId}&from={DateTimeOffset.UtcNow:O}&to={DateTimeOffset.UtcNow.AddDays(3):O}".Replace("+", "%2B")), Ct);
        mine.EnumerateArray().Select(a => a.GetProperty("status").GetString()).ShouldBe(["Confirmed", "Declined", "Expired"]);
        (await ana.Client.GetAsync(new Uri(w.Url($"appointments?providerGymUserId={w.ProviderId}&from=2026-01-01T00:00:00Z&to=2026-01-02T00:00:00Z"), UriKind.Relative), Ct))
            .ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");

        // Held or missed: only after the start.
        (await w.Provider.PostAsJsonAsync(w.Url($"appointments/{id}/finish"), new { attended = true }, Ct)).ShouldBeProblem(HttpStatusCode.Conflict, "scheduling.appointment_not_started");
        await TestData.ExecuteAsync(Admin, "UPDATE scheduling.appointments SET starts_at = now() - interval '30 minutes', ends_at = now() + interval '30 minutes' WHERE id = $1", id);
        var finished = await w.Provider.PostAsJsonAsync(w.Url($"appointments/{id}/finish"), new { attended = false }, Ct);
        (await finished.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("status").GetString().ShouldBe("NoShow");
    }

    [Fact]
    public async Task One_provider_one_appointment_at_a_time_and_not_while_teaching_a_class()
    {
        var w = await WorldAsync();
        var members = new List<Person>();
        for (var i = 0; i < 5; i++)
        {
            members.Add(await w.MemberAsync());
        }

        var slot = (await w.SlotsAsync(members[0], w.Massage))[4];
        var answers = await Task.WhenAll(members.Select(m => w.BookAsync(m, w.Massage, slot)));
        answers.Count(a => a.StatusCode == HttpStatusCode.Created).ShouldBe(1);
        answers.Where(a => a.StatusCode != HttpStatusCode.Created).ShouldAllBe(a => a.StatusCode == HttpStatusCode.Conflict);
        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM billing.entitlement_usages WHERE reference_type = 'Appointment' AND gym_id = $1", w.Gym))
            .ShouldBe(1, "refused ones cost nothing");

        // A class the provider teaches takes its time out of the slots.
        var classSlot = (await w.SlotsAsync(members[0], w.Massage))[6];
        await w.ClassAsync(classSlot);
        (await w.SlotsAsync(members[0], w.Massage)).ShouldNotContain(classSlot);
        (await w.BookAsync(members[1], w.Massage, classSlot)).ShouldBeProblem(HttpStatusCode.Conflict, "scheduling.slot_unavailable");
    }

    [Fact]
    public async Task The_first_confirmed_appointment_with_a_trainer_makes_the_member_their_personal_client()
    {
        var w = await WorldAsync();
        var (ana, bojan) = (await w.MemberAsync(), await w.MemberAsync());
        var slots = await w.SlotsAsync(ana, w.Massage);
        (await w.BookAsync(ana, w.Massage, slots[0])).StatusCode.ShouldBe(HttpStatusCode.Created); // instant: confirmed now
        (await w.BookAsync(ana, w.Massage, slots[2])).StatusCode.ShouldBe(HttpStatusCode.Created); // a second one: still one client
        var request = await (await w.BookAsync(bojan, w.Pt, slots[4])).Content.ReadFromJsonAsync<JsonElement>(Ct);
        (await w.Provider.PostAsync(new Uri(w.Url($"appointments/{request.GetProperty("id").GetGuid()}/approve"), UriKind.Relative), null, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        // Deliver the outbox's "appointment confirmed" events to Billing, twice (a redelivery must change nothing).
        var events = (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM scheduling.outbox_messages WHERE type = 'scheduling.appointment_confirmed' AND tenant_gym_id = $1", w.Gym));
        events.ShouldBe(3);
        var specialist = await TestData.AddPersonAsync(Admin, w.Gym, roles: ["Specialist"]);
        async Task Deliver(Guid provider, Guid member)
        {
            using var scope = fixture.Api.Services.CreateScope();
            scope.ServiceProvider.GetRequiredService<LiftArena.SharedKernel.Tenancy.TenantContext>().SelectGym(w.Gym);
            foreach (var handler in scope.ServiceProvider.GetServices<LiftArena.SharedKernel.Messaging.IDomainEventHandler<LiftArena.Scheduling.Contracts.AppointmentConfirmed>>())
            {
                await handler.HandleAsync(new(Guid.CreateVersion7(), provider, member, w.Massage, DateTimeOffset.UtcNow.AddDays(1), DateTimeOffset.UtcNow), Ct);
            }
        }

        foreach (var _ in Enumerable.Range(0, 2))
        {
            await Deliver(w.ProviderId, ana.GymUserId);
            await Deliver(w.ProviderId, ana.GymUserId);
            await Deliver(w.ProviderId, bojan.GymUserId);
            await Deliver(specialist.GymUserId, bojan.GymUserId); // massage with a specialist: nobody's client
        }

        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM billing.trainer_assignments WHERE gym_id = $1 AND type = 'Personal'", w.Gym))
            .ShouldBe(2, "one per trainer and member, none for the specialist");
        var mine = await w.Provider.GetFromJsonAsync<JsonElement>(w.Url("trainers/me/members"), Ct);
        mine.EnumerateArray().Select(m => m.GetProperty("gymUserId").GetGuid()).Order().ShouldBe(new[] { ana.GymUserId, bojan.GymUserId }.Order());
        mine.EnumerateArray().ShouldAllBe(m => m.GetProperty("type").GetString() == "Personal");
    }

    [Fact]
    public async Task A_weekly_series_shows_conflicts_books_the_free_dates_and_is_approved_and_cancelled_in_one_go()
    {
        var w = await WorldAsync();
        var (ana, bojan) = (await w.MemberAsync(), await w.MemberAsync());
        var first = (await w.SlotsAsync(ana, w.Pt))[^1]; // tomorrow 19:00, far from the cancel limit
        (await w.BookAsync(bojan, w.Massage, first)).StatusCode.ShouldBe(HttpStatusCode.Created); // week 1 is taken

        var preview = await PostJsonAsync(ana.Client, w.Url("appointment-series/preview"), new { serviceId = w.Pt, providerGymUserId = w.ProviderId, startsAt = first, weeks = 4 });
        preview.GetProperty("dates").EnumerateArray().Select(d => d.GetProperty("free").GetBoolean()).ShouldBe([false, true, true, true]);
        preview.GetProperty("remaining").GetInt32().ShouldBe(10);
        var free = preview.GetProperty("dates").EnumerateArray().Where(d => d.GetProperty("free").GetBoolean()).Select(d => d.GetProperty("startsAt").GetDateTimeOffset()).ToList();
        free.Select(d => TimeZoneInfo.ConvertTime(d, TimeZoneInfo.FindSystemTimeZoneById("Europe/Skopje")).TimeOfDay).Distinct().Count().ShouldBe(1, "same local time every week");

        // The taken week moves to another free time that day (#204); series slots may reach past the booking window.
        var skopje = TimeZoneInfo.FindSystemTimeZoneById("Europe/Skopje");
        string Day(DateTimeOffset d) => TimeZoneInfo.ConvertTime(d, skopje).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        async Task<List<DateTimeOffset>> Slots(DateTimeOffset day, bool series) =>
            [.. (await ana.Client.GetFromJsonAsync<JsonElement>(w.Url($"providers/{w.ProviderId}/slots?serviceId={w.Pt}&from={Day(day)}&to={Day(day)}&series={series}"), Ct))
                .EnumerateArray().Select(x => x.GetProperty("startsAt").GetDateTimeOffset())];
        (await Slots(first.AddDays(70), series: false)).ShouldBeEmpty("past the normal booking window");
        (await Slots(first.AddDays(70), series: true)).ShouldNotBeEmpty("a series may reach that far");
        // The latest other time that day: like `first`, always outside the 12-hour free-cancellation limit whenever this runs.
        var moved = (await Slots(first, series: true)).Where(x => x < first).Max();
        free.Insert(0, moved);

        var series = await SeriesAsync(ana, w, free);
        series.GetProperty("appointments").EnumerateArray().Select(a => a.GetProperty("status").GetString()).ShouldBe(["Requested", "Requested", "Requested", "Requested"]);
        series.GetProperty("skipped").GetArrayLength().ShouldBe(0);
        var seriesId = series.GetProperty("id").GetGuid();
        (await TestData.ScalarAsync<long>(Admin, "SELECT coalesce(sum(-u.delta), 0) FROM billing.entitlement_usages u JOIN scheduling.appointments a ON a.id = u.reference_id WHERE a.series_id = $1", seriesId))
            .ShouldBe(4, "one use per appointment");

        // Each date is an ordinary appointment: the database still refuses an overlapping copy for the provider.
        var overlap = await Should.ThrowAsync<Npgsql.PostgresException>(() => TestData.ExecuteAsync(Admin,
            """
            INSERT INTO scheduling.appointments
            SELECT (jsonb_populate_record(NULL::scheduling.appointments, to_jsonb(a) || jsonb_build_object('id', gen_random_uuid()))).*
            FROM scheduling.appointments a WHERE a.series_id = $1 LIMIT 1
            """, seriesId));
        overlap.SqlState.ShouldBe(Npgsql.PostgresErrorCodes.ExclusionViolation);

        (await ana.Client.PostAsync(new Uri(w.Url($"appointment-series/{seriesId}/approve"), UriKind.Relative), null, Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "scheduling.series_not_found");
        var approved = await PostJsonAsync(w.Provider, w.Url($"appointment-series/{seriesId}/approve"), new { });
        approved.GetProperty("appointments").EnumerateArray().Select(a => a.GetProperty("status").GetString()).ShouldAllBe(s => s == "Confirmed");

        var cancelled = await PostJsonAsync(ana.Client, w.Url($"appointment-series/{seriesId}/cancel"), new { });
        cancelled.GetProperty("appointments").EnumerateArray().Select(a => a.GetProperty("status").GetString()).ShouldAllBe(s => s == "Cancelled");
        (await TestData.ScalarAsync<long>(Admin, "SELECT coalesce(sum(-u.delta), 0) FROM billing.entitlement_usages u JOIN scheduling.appointments a ON a.id = u.reference_id WHERE a.series_id = $1", seriesId))
            .ShouldBe(0, "cancelled in time: every use back");
    }

    [Fact]
    public async Task A_series_the_plan_only_partly_covers_books_what_it_covers_and_lists_the_rest()
    {
        var w = await WorldAsync();
        var ana = await w.MemberAsync();
        await TestData.ExecuteAsync(Admin, "UPDATE billing.plan_entitlements SET quantity = 2 WHERE service_id = $1", w.Massage);
        var first = (await w.SlotsAsync(ana, w.Massage))[^1];
        var preview = await PostJsonAsync(ana.Client, w.Url("appointment-series/preview"), new { serviceId = w.Massage, providerGymUserId = w.ProviderId, startsAt = first, weeks = 3 });
        preview.GetProperty("remaining").GetInt32().ShouldBe(2, "the app warns: 3 dates, 2 left");
        var dates = preview.GetProperty("dates").EnumerateArray().Select(d => d.GetProperty("startsAt").GetDateTimeOffset()).ToList();

        var series = await SeriesAsync(ana, w, dates, w.Massage);
        series.GetProperty("appointments").EnumerateArray().Select(a => a.GetProperty("status").GetString()).ShouldBe(["Confirmed", "Confirmed"], "no approval needed");
        series.GetProperty("skipped").EnumerateArray().Select(s => s.GetProperty("code").GetString()).ShouldBe(["scheduling.not_covered"]);

        (await PostAsync(ana, w, dates, w.Massage)).ShouldBeProblem(HttpStatusCode.Conflict, "scheduling.series_nothing_booked");
    }

    private async Task<JsonElement> PostJsonAsync(HttpClient client, string url, object body)
    {
        var response = await client.PostAsJsonAsync(url, body, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private Task<HttpResponseMessage> PostAsync(Person member, World w, IReadOnlyList<DateTimeOffset> dates, Guid? service = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, w.Url("appointment-series"))
        {
            Content = JsonContent.Create(new { serviceId = service ?? w.Pt, providerGymUserId = w.ProviderId, dates }),
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        return member.Client.SendAsync(request, Ct);
    }

    private async Task<JsonElement> SeriesAsync(Person member, World w, IReadOnlyList<DateTimeOffset> dates, Guid? service = null)
    {
        var response = await PostAsync(member, w, dates, service);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private sealed record Person(Guid UserId, Guid GymUserId, HttpClient Client);

    private Task<long> UsesAsync(JsonElement appointment) =>
        TestData.ScalarAsync<long>(Admin, "SELECT coalesce(sum(-delta), 0) FROM billing.entitlement_usages WHERE reference_type = 'Appointment' AND reference_id = $1",
            appointment.GetProperty("id").GetGuid());

    private sealed class World(AppointmentTests t, Guid gym, HttpClient owner, Guid location, Guid offer, Guid massage, Guid pt, Person provider)
    {
        public Guid Gym => gym;

        public HttpClient Owner => owner;

        public HttpClient Provider => t.ClientFor(provider.UserId);

        public Person ProviderAsMember => provider;

        public Guid ProviderId => provider.GymUserId;

        public Guid Massage => massage;

        public Guid Pt => pt;

        public string Url(string path) => $"/api/v1/gyms/{gym}/{path}";

        public async Task<Person> MemberAsync()
        {
            var person = await TestData.AddPersonAsync(t.Admin, gym, roles: ["Member"]);
            var sale = new HttpRequestMessage(HttpMethod.Post, Url($"members/{person.GymUserId}/plans")) { Content = JsonContent.Create(new { planId = offer, method = "Cash" }) };
            sale.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            var sold = await owner.SendAsync(sale, t.Ct);
            sold.StatusCode.ShouldBe(HttpStatusCode.Created, await sold.Content.ReadAsStringAsync(t.Ct));
            return new Person(person.UserId, person.GymUserId, t.ClientFor(person.UserId));
        }

        public async Task<List<DateTimeOffset>> SlotsAsync(Person member, Guid service)
        {
            var slots = await member.Client.GetFromJsonAsync<JsonElement>(Url($"providers/{provider.GymUserId}/slots?serviceId={service}&from={Tomorrow}&to={Tomorrow}"), t.Ct);
            return [.. slots.EnumerateArray().Select(s => s.GetProperty("startsAt").GetDateTimeOffset())];
        }

        public Task<HttpResponseMessage> BookAsync(Person member, Guid service, DateTimeOffset startsAt)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, Url("appointments"))
            {
                Content = JsonContent.Create(new { serviceId = service, providerGymUserId = provider.GymUserId, startsAt }),
            };
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            return member.Client.SendAsync(request, t.Ct);
        }

        public async Task ClassAsync(DateTimeOffset startsAt)
        {
            var service = await t.IdAsync(owner, Url("services"), new { name = "Group classes", kind = "Class" });
            var type = await t.IdAsync(owner, Url("class-types"), new { name = "Spin", serviceId = service, color = "#3B82F6", defaultDurationMinutes = 45, defaultCapacity = 12 });
            var space = await t.IdAsync(owner, Url($"locations/{location}/spaces"), new { name = "Studio A", capacity = 40 });
            await t.IdAsync(owner, Url("class-sessions"), new
            {
                classTypeId = type, spaceId = space, trainerGymUserId = provider.GymUserId, startsAt = startsAt.AddMinutes(15), durationMinutes = 30, capacity = 10,
            });
        }
    }

    private async Task<World> WorldAsync()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var location = Guid.CreateVersion7();
        await TestData.ExecuteAsync(Admin,
            "INSERT INTO tenancy.locations (id, gym_id, name, time_zone, is_active, created_at, updated_at) VALUES ($1, $2, 'Centar', 'Europe/Skopje', true, now(), now())", location, gym);
        var owner = fixture.Api.ClientFor((await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"])).UserId);
        var provider = await TestData.AddPersonAsync(Admin, gym, roles: ["Trainer"]);
        await TestData.ExecuteAsync(Admin, "INSERT INTO tenancy.staff_locations (gym_user_id, gym_id, location_id, created_at, updated_at) VALUES ($1, $2, $3, now(), now())", provider.GymUserId, gym, location);
        var massage = await IdAsync(owner, $"/api/v1/gyms/{gym}/services", new { name = "Massage", kind = "Appointment", requiresApproval = false, durationMinutes = 60 });
        var pt = await IdAsync(owner, $"/api/v1/gyms/{gym}/services", new { name = "Personal training", kind = "Appointment", requiresApproval = true, durationMinutes = 60 });
        (await owner.PutAsJsonAsync($"/api/v1/gyms/{gym}/staff/{provider.GymUserId}/services", new { serviceIds = new[] { massage, pt } }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var week = Enum.GetNames<DayOfWeek>().Select(day => new { locationId = location, dayOfWeek = day, startTimeLocal = "08:00", endTimeLocal = "20:00", validFrom = (string?)null });
        var hours = await owner.PutAsJsonAsync($"/api/v1/gyms/{gym}/staff/{provider.GymUserId}/availability", new { intervals = week }, Ct);
        hours.StatusCode.ShouldBe(HttpStatusCode.OK, await hours.Content.ReadAsStringAsync(Ct));
        var offer = await IdAsync(owner, $"/api/v1/gyms/{gym}/plans", new
        {
            name = "Wellness", price = new { amount = 300000, currency = "MKD" }, billingType = "Recurring", interval = "Month", locationAccess = "AllLocations",
            minimumCommitmentMonths = 0, maxFreezeDaysPerYear = 0,
            entitlements = new[]
            {
                new { serviceId = massage, allowanceType = "Total", quantity = 10, period = (string?)null },
                new { serviceId = pt, allowanceType = "Total", quantity = 10, period = (string?)null },
            },
        });
        return new World(this, gym, owner, location, offer, massage, pt, new Person(provider.UserId, provider.GymUserId, fixture.Api.ClientFor(provider.UserId)));
    }

    private async Task<Guid> IdAsync(HttpClient client, string url, object body)
    {
        var response = await client.PostAsJsonAsync(url, body, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }
}
