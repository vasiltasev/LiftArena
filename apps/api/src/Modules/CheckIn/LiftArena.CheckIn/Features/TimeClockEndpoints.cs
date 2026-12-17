using System.Globalization;
using System.Text;
using FluentValidation;
using LiftArena.CheckIn.Domain;
using LiftArena.CheckIn.Persistence;
using LiftArena.Identity.Contracts;
using LiftArena.Scheduling.Contracts;
using LiftArena.SharedKernel.Auditing;
using LiftArena.SharedKernel.Authorization;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.SharedKernel.Web;
using LiftArena.Tenancy.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.CheckIn.Features;

/// <param name="ClockedInSince">The entry opened today, if clocked in now.</param>
internal sealed record MyTimeClockResponse(bool ClockedIn, DateTimeOffset? ClockedInSince, Guid? LocationId, int NeedsReview);

/// <param name="NeedsReview">Still open after the day it started: the manager corrects it.</param>
internal sealed record TimeClockEntryResponse(
    Guid Id, Guid GymUserId, string FirstName, string LastName, Guid LocationId, DateTimeOffset ClockInAt, DateTimeOffset? ClockOutAt, double? Hours,
    bool NeedsReview, DateTimeOffset? OriginalClockInAt, DateTimeOffset? OriginalClockOutAt, string? EditReason, DateTimeOffset? EditedAt);

internal sealed record CorrectEntryRequest(DateTimeOffset ClockInAt, DateTimeOffset? ClockOutAt, string Reason);

internal sealed class CorrectEntryValidator : AbstractValidator<CorrectEntryRequest>
{
    public CorrectEntryValidator()
    {
        RuleFor(r => r.Reason).Must(r => !string.IsNullOrWhiteSpace(r)).WithErrorCode("common.required").MaximumLength(500).WithErrorCode("common.too_long");
        RuleFor(r => r.ClockOutAt).Must((r, end) => end is null || (end > r.ClockInAt && end - r.ClockInAt <= TimeSpan.FromHours(24)))
            .WithErrorCode(TimeClockEndpoints.TimesInvalid);
    }
}

internal sealed record TimesheetRow(Guid GymUserId, string FirstName, string LastName, double Hours, int Entries, int OpenEntries, int Classes, int Appointments);

/// <summary>
/// The staff time clock (#131): my status for the app's Clock in / out, entries (one's own, or a manager's view of their
/// locations), corrections with a reason (original times kept), and timesheets: hours per staff member with the classes
/// and appointments they delivered, as JSON or CSV. No payroll, no shifts (removed from scope 2026-12-11).
/// </summary>
internal static class TimeClockEndpoints
{
    public const string TimesInvalid = "checkin.time_clock_times_invalid";

    private static readonly Error EntryNotFound = Error.NotFound("checkin.time_clock_entry_not_found", "No such time clock entry.");

    private static readonly Error RangeInvalid = Error.Validation("checkin.timesheet_range_invalid", "Choose up to 93 days, the start before the end.");

    public static void Map(RouteGroupBuilder gym)
    {
        gym.MapGet("/me/time-clock", MineAsync).WithName("GetMyTimeClock").WithTags("Time clock")
            .WithSummary("Am I clocked in now? (staff)").RequirePermission(Permissions.GymRead);

        gym.MapGet("/time-clock/entries", EntriesAsync).WithName("GetTimeClockEntries").WithTags("Time clock")
            .WithSummary("Time clock entries in a range: one's own, or everyone's at the manager's locations").RequirePermission(Permissions.GymRead);

        gym.MapPatch("/time-clock/entries/{id:guid}", CorrectAsync).WithName("CorrectTimeClockEntry").WithTags("Time clock")
            .WithSummary("Correct an entry with a reason; the original times are kept (Owner, Manager)").RequirePermission(Permissions.TimeClockManage)
            .WithValidation<CorrectEntryRequest>().ProducesProblem(StatusCodes.Status404NotFound);

        gym.MapGet("/timesheets", TimesheetAsync).WithName("GetTimesheet").WithTags("Time clock")
            .WithSummary("Hours per staff member with classes and appointments delivered; format=csv for a file (Owner, Manager)")
            .RequirePermission(Permissions.TimeClockManage).ProducesProblem(StatusCodes.Status400BadRequest);
    }

    private static async Task<Ok<MyTimeClockResponse>> MineAsync(ITenantContext tenant, CheckInDbContext db, ITenancyApi tenancy, TimeProvider clock, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var zone = await GymZoneAsync(tenancy, tenant.GymId!.Value, cancellationToken);
        var open = await db.TimeClock.AsNoTracking().Where(e => e.GymUserId == tenant.GymUserId && e.ClockOutAt == null).ToListAsync(cancellationToken);
        var today = open.Where(e => !e.NeedsReview(now, zone)).MaxBy(e => e.ClockInAt);
        return TypedResults.Ok(new MyTimeClockResponse(today is not null, today?.ClockInAt, today?.LocationId, open.Count(e => e.NeedsReview(now, zone))));
    }

    private static async Task<Ok<List<TimeClockEntryResponse>>> EntriesAsync(
        DateOnly from, DateOnly to, Guid? gymUserId, ITenantContext tenant, CheckInDbContext db, ITenancyApi tenancy, IIdentityApi identity, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var manager = tenant.HasPermission(Permissions.TimeClockManage);
        var person = manager ? gymUserId : tenant.GymUserId; // staff see only their own
        var zone = await GymZoneAsync(tenancy, tenant.GymId!.Value, cancellationToken);
        var (start, end) = (Midnight(from, zone), Midnight(to.AddDays(1), zone));
        var rows = await db.TimeClock.AsNoTracking()
            .Where(e => e.ClockInAt >= start && e.ClockInAt < end && (person == null || e.GymUserId == person))
            .OrderByDescending(e => e.ClockInAt).Take(1000).ToListAsync(cancellationToken);
        rows = [.. rows.Where(e => !manager || e.GymUserId == tenant.GymUserId || tenant.CanActAt(e.LocationId))];
        var names = await NamesAsync(tenancy, identity, tenant.GymId!.Value, [.. rows.Select(e => e.GymUserId)], cancellationToken);
        var now = clock.GetUtcNow();
        return TypedResults.Ok(rows.Select(e => Response(e, names, now, zone)).ToList());
    }

    private static async Task<Results<Ok<TimeClockEntryResponse>, ProblemHttpResult>> CorrectAsync(
        Guid id, CorrectEntryRequest request, ITenantContext tenant, CheckInDbContext db, ITenancyApi tenancy, IIdentityApi identity, TimeProvider clock,
        IAuditLog audit, CancellationToken cancellationToken)
    {
        if (await db.TimeClock.FirstOrDefaultAsync(e => e.Id == id, cancellationToken) is not { } entry || !tenant.CanActAt(entry.LocationId))
        {
            return EntryNotFound.ToProblem();
        }

        var now = clock.GetUtcNow();
        var before = new { clockInAt = entry.ClockInAt, clockOutAt = entry.ClockOutAt };
        entry.Correct(request.ClockInAt.ToUniversalTime(), request.ClockOutAt?.ToUniversalTime(), tenant.GymUserId!.Value, request.Reason.Trim(), now);
        audit.Record(db, new AuditRecord(
            AuditActions.TimeEntryCorrected, "TimeClockEntry", entry.Id,
            Before: before, After: new { clockInAt = entry.ClockInAt, clockOutAt = entry.ClockOutAt },
            Reason: request.Reason, LocationId: entry.LocationId, SubjectGymUserId: entry.GymUserId));
        await db.SaveChangesAsync(cancellationToken);
        var zone = await GymZoneAsync(tenancy, tenant.GymId!.Value, cancellationToken);
        var names = await NamesAsync(tenancy, identity, tenant.GymId!.Value, [entry.GymUserId], cancellationToken);
        return TypedResults.Ok(Response(entry, names, now, zone));
    }

    private static async Task<Results<Ok<List<TimesheetRow>>, FileContentHttpResult, ProblemHttpResult>> TimesheetAsync(
        DateOnly from, DateOnly to, Guid? locationId, string? format, ITenantContext tenant, CheckInDbContext db, ITenancyApi tenancy, IIdentityApi identity,
        ISchedulingApi scheduling, CancellationToken cancellationToken)
    {
        if (to < from || to.DayNumber - from.DayNumber > 92)
        {
            return RangeInvalid.ToProblem();
        }

        if (locationId is { } only && !tenant.CanActAt(only))
        {
            return AccessErrors.Forbidden.ToProblem();
        }

        var zone = await GymZoneAsync(tenancy, tenant.GymId!.Value, cancellationToken);
        var (start, end) = (Midnight(from, zone), Midnight(to.AddDays(1), zone));
        var entries = (await db.TimeClock.AsNoTracking()
                .Where(e => e.ClockInAt >= start && e.ClockInAt < end && (locationId == null || e.LocationId == locationId))
                .ToListAsync(cancellationToken))
            .Where(e => tenant.CanActAt(e.LocationId)).ToList();
        var delivered = await scheduling.GetDeliveredWorkAsync(start, end, locationId, cancellationToken);
        var people = entries.Select(e => e.GymUserId).Union(delivered.Keys).ToList();
        var names = await NamesAsync(tenancy, identity, tenant.GymId!.Value, people, cancellationToken);
        var rows = people.Select(id =>
        {
            var mine = entries.Where(e => e.GymUserId == id).ToList();
            var work = delivered.GetValueOrDefault(id) ?? new DeliveredWork(0, 0);
            var (first, last) = names.GetValueOrDefault(id, ("", ""));
            return new TimesheetRow(
                id, first, last, Math.Round(mine.Where(e => e.ClockOutAt is not null).Sum(e => (e.ClockOutAt!.Value - e.ClockInAt).TotalHours), 2),
                mine.Count, mine.Count(e => e.ClockOutAt is null), work.Classes, work.Appointments);
        }).OrderBy(r => r.FirstName, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.LastName, StringComparer.CurrentCultureIgnoreCase).ToList();

        if (string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase))
        {
            var csv = new StringBuilder("Staff,Hours,Entries,Open entries,Classes,Appointments\n");
            foreach (var r in rows)
            {
                csv.Append(CultureInfo.InvariantCulture, $"{Csv($"{r.FirstName} {r.LastName}".Trim())},{r.Hours.ToString("0.00", CultureInfo.InvariantCulture)},{r.Entries},{r.OpenEntries},{r.Classes},{r.Appointments}\n");
            }

            // UTF-8 with a byte order mark, so spreadsheet apps read Cyrillic names correctly.
            return TypedResults.File([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(csv.ToString())], "text/csv", $"timesheet-{from:yyyy-MM-dd}-{to:yyyy-MM-dd}.csv");
        }

        return TypedResults.Ok(rows);
    }

    // ---------- shared ----------

    private static string Csv(string value) => value.IndexOfAny([',', '"', '\n']) >= 0 ? $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : value;

    private static TimeClockEntryResponse Response(TimeClockEntry e, IReadOnlyDictionary<Guid, (string First, string Last)> names, DateTimeOffset now, TimeZoneInfo zone)
    {
        var (first, last) = names.GetValueOrDefault(e.GymUserId, ("", ""));
        return new TimeClockEntryResponse(
            e.Id, e.GymUserId, first, last, e.LocationId, e.ClockInAt, e.ClockOutAt, e.ClockOutAt is { } outAt ? Math.Round((outAt - e.ClockInAt).TotalHours, 2) : null,
            e.NeedsReview(now, zone), e.OriginalClockInAt, e.OriginalClockOutAt, e.EditReason, e.EditedAt);
    }

    private static async Task<IReadOnlyDictionary<Guid, (string First, string Last)>> NamesAsync(
        ITenancyApi tenancy, IIdentityApi identity, Guid gymId, IReadOnlyCollection<Guid> gymUserIds, CancellationToken cancellationToken)
    {
        var people = await tenancy.GetGymUsersAsync(gymId, [.. gymUserIds.Distinct()], cancellationToken);
        var contacts = (await identity.GetContactsAsync([.. people.Select(p => p.UserId)], cancellationToken)).ToDictionary(c => c.UserId);
        return people.Where(p => contacts.ContainsKey(p.UserId)).ToDictionary(p => p.Id, p => (contacts[p.UserId].FirstName, contacts[p.UserId].LastName));
    }

    private static async Task<TimeZoneInfo> GymZoneAsync(ITenancyApi tenancy, Guid gymId, CancellationToken cancellationToken) =>
        TimeZoneInfo.FindSystemTimeZoneById((await tenancy.GetGymByIdAsync(gymId, cancellationToken))?.DefaultTimeZone ?? "Europe/Skopje");

    private static DateTimeOffset Midnight(DateOnly day, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
    }
}
