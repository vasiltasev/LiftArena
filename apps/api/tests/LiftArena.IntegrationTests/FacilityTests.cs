using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace LiftArena.IntegrationTests;

/// <summary>#127 facilities: slots from opening hours, places per slot (no overbooking), the door uses the booking, walk-in visits.</summary>
public class FacilityTests(DatabaseFixture fixture)
{
    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient ClientFor(Guid userId) => fixture.Api.ClientFor(userId);

    private static readonly string Tomorrow = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1)).ToString("yyyy-MM-dd");

    [Fact]
    public async Task A_slot_takes_only_its_places_and_the_door_uses_the_booking()
    {
        var w = await WorldAsync();
        var members = new List<Person>();
        for (var i = 0; i < 4; i++)
        {
            members.Add(await w.MemberAsync());
        }

        var facilities = await members[0].Client.GetFromJsonAsync<JsonElement>(w.Url("facilities"), Ct);
        facilities.EnumerateArray().Select(f => $"{f.GetProperty("name").GetString()} {f.GetProperty("requiresBooking").GetBoolean()}").ShouldBe(["Sauna True", "Solarium False"]);

        var slots = await w.SlotsAsync(members[0]);
        slots.GetArrayLength().ShouldBe(16, "06:00–22:00 in 60-minute slots");
        var start = slots[slots.GetArrayLength() - 1].GetProperty("startsAt").GetDateTimeOffset(); // tomorrow's last slot: always outside the 12-hour cancel limit

        var answers = await Task.WhenAll(members.Take(3).Select(m => w.BookAsync(m, start)));
        answers.Count(a => a.StatusCode == HttpStatusCode.Created).ShouldBe(2, "2 places per slot");
        answers.Where(a => a.StatusCode != HttpStatusCode.Created).ShouldAllBe(a => a.StatusCode == HttpStatusCode.Conflict);
        var winners = members.Take(3).Where((_, i) => answers[i].StatusCode == HttpStatusCode.Created).ToList();
        (await w.BookAsync(winners[0], start)).StatusCode.ShouldBe(HttpStatusCode.Conflict, "full, and already booked");
        (await w.BookAsync(members[3], start.AddMinutes(5))).ShouldBeProblem(HttpStatusCode.Conflict, "scheduling.slot_unavailable");
        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM billing.entitlement_usages WHERE reference_type = 'FacilityBooking' AND gym_id = $1", w.Gym)).ShouldBe(2);

        var slot = (await w.SlotsAsync(winners[1])).EnumerateArray().Single(s => s.GetProperty("startsAt").GetDateTimeOffset() == start);
        slot.GetProperty("booked").GetInt32().ShouldBe(2);
        slot.GetProperty("bookedByMe").GetBoolean().ShouldBeTrue();

        // Cancelling in time gives the place and the visit back.
        var mine = (await winners[1].Client.GetFromJsonAsync<JsonElement>(w.Url("me/facility-bookings"), Ct))[0].GetProperty("id").GetGuid();
        (await winners[1].Client.PostAsync(new Uri(w.Url($"facility-bookings/{mine}/cancel"), UriKind.Relative), null, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await w.BookAsync(members[3], start)).StatusCode.ShouldBe(HttpStatusCode.Created, "the freed place");
        (await TestData.ScalarAsync<long>(Admin, "SELECT coalesce(sum(-delta), 0) FROM billing.entitlement_usages WHERE reference_type = 'FacilityBooking' AND gym_id = $1", w.Gym)).ShouldBe(2);

        // At the sauna door: the booking is the ticket, no second visit counted; no booking, no entry.
        var booking = (await winners[0].Client.GetFromJsonAsync<JsonElement>(w.Url("me/facility-bookings"), Ct))[0].GetProperty("id").GetGuid();
        await TestData.ExecuteAsync(Admin, "UPDATE scheduling.facility_bookings SET starts_at = now() + interval '10 minutes', ends_at = now() + interval '70 minutes' WHERE id = $1", booking);
        var door = await w.VisitAsync(winners[0], w.Sauna);
        door.GetProperty("result").GetString().ShouldBe("Allowed");
        (await TestData.ScalarAsync<string>(Admin, "SELECT status FROM scheduling.facility_bookings WHERE id = $1", booking)).ShouldBe("Attended");
        (await w.VisitAsync(members[3], w.Sauna)).GetProperty("denialReason").GetString().ShouldBe("NoFacilityBooking");
        (await TestData.ScalarAsync<long>(Admin, "SELECT coalesce(sum(-delta), 0) FROM billing.entitlement_usages WHERE gym_id = $1", w.Gym)).ShouldBe(2, "the door used the booking");
    }

    [Fact]
    public async Task Walk_in_visits_count_once_a_day_and_say_whats_left()
    {
        var w = await WorldAsync();
        var ana = await w.MemberAsync();

        var first = await w.VisitAsync(ana, w.Solarium);
        first.GetProperty("result").GetString().ShouldBe("Allowed");
        first.GetProperty("remainingAfter").GetInt32().ShouldBe(9, "10 visits, 1 used");
        var again = await w.VisitAsync(ana, w.Solarium);
        again.GetProperty("isReentry").GetBoolean().ShouldBeTrue("same day: no second visit");
        (await TestData.ScalarAsync<long>(Admin, "SELECT coalesce(sum(-delta), 0) FROM billing.entitlement_usages WHERE gym_id = $1", w.Gym)).ShouldBe(1);

        // A kiosk can stand at a facility door.
        var kiosk = await w.Owner.PostAsJsonAsync(w.Url("devices"), new { name = "Solarium door", locationId = w.Location, serviceId = w.Solarium }, Ct);
        kiosk.StatusCode.ShouldBe(HttpStatusCode.Created, await kiosk.Content.ReadAsStringAsync(Ct));
        (await w.Owner.GetFromJsonAsync<JsonElement>(w.Url("checkins/services"), Ct)).EnumerateArray().Select(s => s.GetProperty("name").GetString())
            .ShouldBe(["Gym access", "Sauna", "Solarium"], "entrance first, then facilities");
    }

    private sealed record Person(Guid UserId, Guid GymUserId, HttpClient Client);

    private sealed class World(FacilityTests t, Guid gym, Guid location, HttpClient owner, Guid offer, Guid sauna, Guid saunaSpace, Guid solarium)
    {
        public Guid Gym => gym;

        public Guid Location => location;

        public HttpClient Owner => owner;

        public Guid Sauna => sauna;

        public Guid Solarium => solarium;

        public string Url(string path) => $"/api/v1/gyms/{gym}/{path}";

        public async Task<Person> MemberAsync()
        {
            var person = await TestData.AddPersonAsync(t.Admin, gym, roles: ["Member"]);
            var sale = new HttpRequestMessage(HttpMethod.Post, Url($"members/{person.GymUserId}/plans")) { Content = JsonContent.Create(new { planId = offer, method = "Cash" }) };
            sale.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            (await owner.SendAsync(sale, t.Ct)).StatusCode.ShouldBe(HttpStatusCode.Created);
            return new Person(person.UserId, person.GymUserId, t.ClientFor(person.UserId));
        }

        public Task<JsonElement> SlotsAsync(Person member) => member.Client.GetFromJsonAsync<JsonElement>(Url($"spaces/{saunaSpace}/slots?date={Tomorrow}"), t.Ct);

        public Task<HttpResponseMessage> BookAsync(Person member, DateTimeOffset startsAt)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, Url($"spaces/{saunaSpace}/bookings")) { Content = JsonContent.Create(new { startsAt }) };
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            return member.Client.SendAsync(request, t.Ct);
        }

        /// <summary>The desk records a visit by hand (the same gate as a scan at a kiosk tied to the service).</summary>
        public async Task<JsonElement> VisitAsync(Person member, Guid service)
        {
            var visit = await owner.PostAsJsonAsync(Url("checkins/manual"), new { gymUserId = member.GymUserId, locationId = location, serviceId = service }, t.Ct);
            visit.StatusCode.ShouldBe(HttpStatusCode.OK, await visit.Content.ReadAsStringAsync(t.Ct));
            return await visit.Content.ReadFromJsonAsync<JsonElement>(t.Ct);
        }
    }

    private async Task<World> WorldAsync()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var location = Guid.CreateVersion7();
        await TestData.ExecuteAsync(Admin,
            "INSERT INTO tenancy.locations (id, gym_id, name, time_zone, is_active, created_at, updated_at) VALUES ($1, $2, 'Centar', 'Europe/Skopje', true, now(), now())", location, gym);
        var owner = fixture.Api.ClientFor((await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"])).UserId);
        var week = Enum.GetNames<DayOfWeek>().Select(day => new { dayOfWeek = day, intervals = new[] { new { opensTimeLocal = "06:00", closesTimeLocal = "22:00" } } });
        (await TestData.PutLocationHoursAsync(fixture.AdminConnectionString, owner, gym, location, new { days = week }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var access = await IdAsync(owner, $"/api/v1/gyms/{gym}/services", new { name = "Gym access", kind = "Access" });
        var sauna = await IdAsync(owner, $"/api/v1/gyms/{gym}/services", new { name = "Sauna", kind = "Facility", requiresBooking = true });
        var solarium = await IdAsync(owner, $"/api/v1/gyms/{gym}/services", new { name = "Solarium", kind = "Facility", requiresBooking = false });
        var saunaSpace = await IdAsync(owner, $"/api/v1/gyms/{gym}/locations/{location}/spaces", new { name = "Sauna", capacity = 6, serviceId = sauna, slotMinutes = 60, slotCapacity = 2 });
        await IdAsync(owner, $"/api/v1/gyms/{gym}/locations/{location}/spaces", new { name = "Solarium", capacity = 1, serviceId = solarium });
        var offer = await IdAsync(owner, $"/api/v1/gyms/{gym}/plans", new
        {
            name = "Wellness", price = new { amount = 300000, currency = "MKD" }, billingType = "Recurring", interval = "Month", locationAccess = "AllLocations",
            minimumCommitmentMonths = 0, maxFreezeDaysPerYear = 0,
            entitlements = new[]
            {
                new { serviceId = access, allowanceType = "Unlimited", quantity = (int?)null },
                new { serviceId = sauna, allowanceType = "Total", quantity = (int?)10 },
                new { serviceId = solarium, allowanceType = "Total", quantity = (int?)10 },
            },
        });
        return new World(this, gym, location, owner, offer, sauna, saunaSpace, solarium);
    }

    private async Task<Guid> IdAsync(HttpClient client, string url, object body)
    {
        var response = await client.PostAsJsonAsync(url, body, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }
}
