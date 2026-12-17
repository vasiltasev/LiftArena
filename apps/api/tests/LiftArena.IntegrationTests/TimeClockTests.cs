using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using LiftArena.CheckIn.Domain;
using LiftArena.SharedKernel.Auditing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace LiftArena.IntegrationTests;

/// <summary>#131 staff time clock: TimeClock codes switch clocked-in state, only for staff of the location; corrections; timesheets.</summary>
public sealed class TimeClockTests(DatabaseFixture fixture)
{
    private readonly CheckInWorld _world = new(fixture);

    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    private string ClockCode(Guid gymUserId, long window)
    {
        var key = fixture.Api.Services.GetRequiredService<IOptions<CheckInOptions>>().Value.MasterKeyBytes;
        return QrCodes.Code(QrCodes.Secret(key, gymUserId, 1), 1, gymUserId, window, CodePurpose.TimeClock);
    }

    [Fact]
    public async Task Staff_clock_in_and_out_at_their_location_and_managers_correct_entries_with_a_reason()
    {
        var desk = await _world.DeskAsync(Ct);
        var url = (string path) => $"/api/v1/gyms/{desk.Gym}/{path}";
        var deskClient = _world.Client(desk.DeskUserId);
        var trainerUser = await _world.AccountAsync(Ct);
        var trainer = await TestData.AddUserToGymAsync(Admin, desk.Gym, trainerUser, "Active", null, "Trainer");
        await TestData.AssignLocationAsync(Admin, desk.Gym, trainer, desk.Location);
        var elsewhereUser = await _world.AccountAsync(Ct);
        var elsewhere = await TestData.AddUserToGymAsync(Admin, desk.Gym, elsewhereUser, "Active", null, "Trainer"); // works at no location here
        var owner = _world.Client((await TestData.AddPersonAsync(Admin, desk.Gym, roles: ["Owner"])).UserId);
        foreach (var user in new[] { trainerUser, elsewhereUser, desk.MemberUserId })
        {
            await _world.Client(user).GetFromJsonAsync<JsonElement>(url("me/checkin-credential"), Ct); // the app opened the Check-in tab once
        }

        async Task<JsonElement> Scan(Guid gymUserId, long window)
        {
            var response = await deskClient.PostAsJsonAsync(url("checkins/scan"), new { code = ClockCode(gymUserId, window), locationId = desk.Location }, Ct);
            response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
            return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        }

        // An entry left open yesterday stays open (flagged); today's first scan clocks in anew.
        await TestData.ExecuteAsync(Admin,
            "INSERT INTO checkin.time_clock_entries (id, gym_id, location_id, gym_user_id, clock_in_at, method, created_at, updated_at) VALUES (gen_random_uuid(), $1, $2, $3, now() - interval '2 days', 'QrFrontDesk', now(), now())",
            desk.Gym, desk.Location, trainer);

        var clockIn = await Scan(trainer, CheckInWorld.Now - 1);
        clockIn.GetProperty("result").GetString().ShouldBe("Allowed");
        clockIn.GetProperty("timeClock").GetString().ShouldBe("ClockedIn");
        clockIn.GetProperty("person").GetProperty("firstName").GetString().ShouldBe("Ana");
        var status = await _world.Client(trainerUser).GetFromJsonAsync<JsonElement>(url("me/time-clock"), Ct);
        status.GetProperty("clockedIn").GetBoolean().ShouldBeTrue();
        status.GetProperty("needsReview").GetInt32().ShouldBe(1);
        (await Scan(trainer, CheckInWorld.Now - 1)).GetProperty("denialReason").GetString().ShouldBe("AlreadyUsed");
        (await Scan(trainer, CheckInWorld.Now)).GetProperty("timeClock").GetString().ShouldBe("ClockedOut");
        (await Scan(elsewhere, CheckInWorld.Now)).GetProperty("denialReason").GetString().ShouldBe("NotStaffHere");
        (await Scan(desk.MemberGymUserId, CheckInWorld.Now)).GetProperty("denialReason").GetString().ShouldBe("NotStaffHere");
        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM checkin.check_ins WHERE gym_id = $1 AND result = 'Allowed'", desk.Gym))
            .ShouldBe(0, "clocking in isn't entering the gym (occupancy)");

        // The manager sees the forgotten entry and closes it with a reason; the scanned times are kept.
        // The gym's date, not UTC's: just after midnight in Skopje they differ, and the API filters by local dates.
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Europe/Skopje")).DateTime);
        var entries = await owner.GetFromJsonAsync<JsonElement>(url($"time-clock/entries?from={today.AddDays(-3):yyyy-MM-dd}&to={today:yyyy-MM-dd}&gymUserId={trainer}"), Ct);
        entries.GetArrayLength().ShouldBe(2);
        var forgotten = entries.EnumerateArray().Single(e => e.GetProperty("needsReview").GetBoolean());
        var clockedInAt = forgotten.GetProperty("clockInAt").GetDateTimeOffset();
        var fix = new { clockInAt = clockedInAt, clockOutAt = clockedInAt.AddHours(8), reason = "Forgot to clock out" };
        (await _world.Client(trainerUser).PatchAsJsonAsync(url($"time-clock/entries/{forgotten.GetProperty("id").GetGuid()}"), fix, Ct)).ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");
        (await owner.PatchAsJsonAsync(url($"time-clock/entries/{forgotten.GetProperty("id").GetGuid()}"), fix with { }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var correction = await AuditTrail.SingleAsync(Admin, desk.Gym, AuditActions.TimeEntryCorrected);
        correction.Reason.ShouldBe("Forgot to clock out");
        correction.LocationId.ShouldBe(desk.Location);
        correction.SubjectGymUserId.ShouldBe(trainer);
        correction.Before!.Value.GetProperty("clockOutAt").ValueKind.ShouldBe(JsonValueKind.Null);
        correction.After!.Value.GetProperty("clockOutAt").GetDateTimeOffset().ShouldBe(clockedInAt.AddHours(8));
        (await owner.PatchAsJsonAsync(url($"time-clock/entries/{forgotten.GetProperty("id").GetGuid()}"), new { clockInAt = clockedInAt, clockOutAt = clockedInAt.AddHours(-1), reason = "x" }, Ct))
            .ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");
        var corrected = (await owner.GetFromJsonAsync<JsonElement>(url($"time-clock/entries?from={today.AddDays(-3):yyyy-MM-dd}&to={today:yyyy-MM-dd}&gymUserId={trainer}"), Ct))
            .EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == forgotten.GetProperty("id").GetGuid());
        corrected.GetProperty("hours").GetDouble().ShouldBe(8);
        corrected.GetProperty("needsReview").GetBoolean().ShouldBeFalse();
        corrected.GetProperty("editReason").GetString().ShouldBe("Forgot to clock out");
        corrected.GetProperty("originalClockOutAt").ValueKind.ShouldBe(JsonValueKind.Null, "it had no clock-out when scanned");
        corrected.GetProperty("originalClockInAt").GetDateTimeOffset().ShouldBe(clockedInAt);

        // Timesheet for the period: 8 corrected hours plus today's short stretch, as JSON and CSV.
        var sheet = await owner.GetFromJsonAsync<JsonElement>(url($"timesheets?from={today.AddDays(-3):yyyy-MM-dd}&to={today:yyyy-MM-dd}"), Ct);
        var row = sheet.EnumerateArray().Single(r => r.GetProperty("gymUserId").GetGuid() == trainer);
        row.GetProperty("hours").GetDouble().ShouldBeInRange(8, 8.1);
        row.GetProperty("entries").GetInt32().ShouldBe(2);
        row.GetProperty("openEntries").GetInt32().ShouldBe(0);
        var csv = await owner.GetAsync(new Uri(url($"timesheets?from={today.AddDays(-3):yyyy-MM-dd}&to={today:yyyy-MM-dd}&format=csv"), UriKind.Relative), Ct);
        csv.Content.Headers.ContentType!.MediaType.ShouldBe("text/csv");
        var text = Encoding.UTF8.GetString(await csv.Content.ReadAsByteArrayAsync(Ct)).TrimStart('﻿');
        text.ShouldStartWith("Staff,Hours,Entries,Open entries,Classes,Appointments\n");
        text.ShouldContain("Ana Petrovska,8.");
        (await deskClient.GetAsync(new Uri(url($"timesheets?from={today:yyyy-MM-dd}&to={today:yyyy-MM-dd}"), UriKind.Relative), Ct)).ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");
    }
}
