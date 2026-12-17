using LiftArena.Billing.Contracts;
using LiftArena.CheckIn.Persistence;
using LiftArena.Scheduling.Contracts;
using LiftArena.SharedKernel.Auditing;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Contracts;
using LiftArena.Waivers.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LiftArena.CheckIn.Domain;

/// <summary>Who is scanning and where: the desk person (front desk) or the device (kiosk), the location, the service.</summary>
internal sealed record Attempt(CheckInMethod Method, Guid LocationId, Guid? ServiceId, Guid? ScannedByGymUserId, Guid? DeviceId);

/// <summary>
/// The door (#41, #43, ADR 0006). The order matters and is the same for every way in:
/// <list type="number">
/// <item>code: signature, this person at this gym, current version (a reset phone's codes fail), fresh window;</item>
/// <item>not used before: the window is claimed first with one atomic UPDATE, so two scans of one code can't both pass;</item>
/// <item>person active at the gym, waiver signed;</item>
/// <item>the service (the location's Access service unless the scan names one: another Access service, or a Facility
/// such as the sauna door, #127);</item>
/// <item>a facility booked in slots: the person's booking now is the ticket (paid when booking), nothing else;</item>
/// <item>same local day, same service, already let in: in again without a second visit (day passes, popping out);</item>
/// <item>otherwise Billing decides and records the use (CanUse, ADR 0003).</item>
/// </list>
/// Every attempt is saved, denied ones too; a code that isn't this gym's reveals no person.
/// </summary>
internal sealed class CheckInGate(
    CheckInDbContext db,
    ITenantContext tenant,
    ITenancyApi tenancy,
    IBillingApi billing,
    IWaiversApi waivers,
    ISchedulingApi scheduling,
    IOptions<CheckInOptions> options,
    IAuditLog audit,
    TimeProvider clock)
{
    public async Task<ScanResult> ScanAsync(string code, Attempt attempt, CancellationToken cancellationToken)
    {
        var record = Start(attempt);
        var parsed = QrCodes.Parse(code);
        if (parsed is null || !QrCodes.HasValidSignature(parsed, options.Value.MasterKeyBytes))
        {
            return Entry(await SaveAsync(record.Deny(DenialReason.InvalidCode), cancellationToken));
        }

        // Row-level security: another gym's member has no credential here, so their (valid) code is just invalid.
        var credential = await db.Credentials.FirstOrDefaultAsync(c => c.GymUserId == parsed.GymUserId, cancellationToken);
        if (credential is null)
        {
            return Entry(await SaveAsync(record.Deny(DenialReason.InvalidCode), cancellationToken));
        }

        record.For(parsed.GymUserId, attempt.ServiceId);
        if (credential.CredentialVersion != parsed.Version)
        {
            return Entry(await SaveAsync(record.Deny(DenialReason.InvalidCode), cancellationToken)); // the phone was reset: shown with the person
        }

        if (!QrCodes.IsFresh(parsed, record.CheckedInAt))
        {
            return Entry(await SaveAsync(record.Deny(DenialReason.ExpiredCode), cancellationToken));
        }

        // One atomic statement claims the window: of two scans of one code at the same moment, exactly one updates the row.
        // (Same idea as booking the last spot in a class.) Older windows of this person are refused from then on.
        var claimed = await db.Database.ExecuteSqlAsync(
            $"""
            UPDATE checkin.checkin_credentials
            SET last_used_window = {parsed.Window}, updated_at = {record.CheckedInAt}
            WHERE gym_user_id = {parsed.GymUserId} AND credential_version = {parsed.Version} AND last_used_window < {parsed.Window}
            """,
            cancellationToken);
        if (claimed == 0)
        {
            return Entry(await SaveAsync(record.Deny(DenialReason.AlreadyUsed), cancellationToken));
        }

        // A staff member's TimeClock code (#131): clock in or out, not an entry.
        return parsed.Purpose == CodePurpose.TimeClock
            ? new ScanResult(null, await ClockAsync(parsed.GymUserId, attempt, record.CheckedInAt, cancellationToken))
            : Entry(await DecideAsync(record, parsed.GymUserId, attempt, cancellationToken));
    }

    private static ScanResult Entry(CheckInRecord record) => new(record, null);

    /// <summary>
    /// The staff time clock (#131): only staff who work at this location; the person's entry opened today closes,
    /// otherwise a new one opens. An entry still open from an earlier day stays open for the manager to correct.
    /// </summary>
    private async Task<TimeClockResult> ClockAsync(Guid gymUserId, Attempt attempt, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var gymId = tenant.GymId!.Value;
        var locations = await tenancy.GetStaffLocationIdsAsync(gymId, gymUserId, cancellationToken);
        if (locations is null || !locations.Contains(attempt.LocationId))
        {
            return new TimeClockResult(attempt.LocationId, at, attempt.Method, gymUserId, DenialReason.NotStaffHere, null, null);
        }

        var zone = TimeZoneInfo.FindSystemTimeZoneById(await tenancy.GetLocationTimeZoneAsync(gymId, attempt.LocationId, cancellationToken) ?? "Europe/Skopje");
        var open = await db.TimeClock.Where(e => e.GymUserId == gymUserId && e.ClockOutAt == null).OrderByDescending(e => e.ClockInAt).ToListAsync(cancellationToken);
        if (open.FirstOrDefault(e => !e.NeedsReview(at, zone)) is { } today)
        {
            today.ClockOut(at);
            await db.SaveChangesAsync(cancellationToken);
            return new TimeClockResult(attempt.LocationId, at, attempt.Method, gymUserId, null, TimeClockAction.ClockedOut, today.Id);
        }

        var entry = TimeClockEntry.ClockIn(gymId, attempt.LocationId, gymUserId, at, attempt.Method);
        db.TimeClock.Add(entry);
        await db.SaveChangesAsync(cancellationToken);
        return new TimeClockResult(attempt.LocationId, at, attempt.Method, gymUserId, null, TimeClockAction.ClockedIn, entry.Id);
    }

    /// <summary>The desk checks someone in by name (dead phone). Null when the person isn't at this gym.</summary>
    public async Task<CheckInRecord?> ManualAsync(Guid gymUserId, Attempt attempt, CancellationToken cancellationToken)
    {
        if (await tenancy.GetGymUserAsync(tenant.GymId!.Value, gymUserId, cancellationToken) is null)
        {
            return null;
        }

        return await DecideAsync(Start(attempt).For(gymUserId, attempt.ServiceId), gymUserId, attempt, cancellationToken);
    }

    /// <summary>What a check-in would answer now, without recording anything (the desk's status card).</summary>
    public async Task<(DenialReason? Denial, bool InGracePeriod)> PreviewAsync(Guid gymUserId, Guid locationId, Guid? serviceId, CancellationToken cancellationToken)
    {
        var gymId = tenant.GymId!.Value;
        if (await PersonDenialAsync(gymId, gymUserId, cancellationToken) is { } denied)
        {
            return (denied, false);
        }

        if (await ServiceAsync(serviceId, cancellationToken) is not { } info)
        {
            return (DenialReason.NoAccessService, false);
        }

        var service = info.Id;
        if (info.RequiresBooking)
        {
            return (null, false); // the booking decides at the door; the status card doesn't use it up
        }

        if (await EarlierTodayAsync(gymId, gymUserId, service, locationId, clock.GetUtcNow(), cancellationToken) is not null)
        {
            return (null, false);
        }

        var decision = await billing.CanUseAsync(gymUserId, service, locationId, clock.GetUtcNow(), cancellationToken);
        return decision.Allowed ? (null, decision.InGracePeriod) : (Map(decision.Denial), false);
    }

    private CheckInRecord Start(Attempt attempt) =>
        CheckInRecord.Start(tenant.GymId!.Value, attempt.LocationId, clock.GetUtcNow(), attempt.Method, attempt.ScannedByGymUserId, attempt.DeviceId);

    private async Task<CheckInRecord> DecideAsync(CheckInRecord record, Guid gymUserId, Attempt attempt, CancellationToken cancellationToken)
    {
        var gymId = tenant.GymId!.Value;
        if (await PersonDenialAsync(gymId, gymUserId, cancellationToken) is { } denied)
        {
            return await SaveAsync(record.Deny(denied), cancellationToken);
        }

        if (await ServiceAsync(attempt.ServiceId, cancellationToken) is not { } info)
        {
            return await SaveAsync(record.Deny(DenialReason.NoAccessService), cancellationToken);
        }

        var service = info.Id;
        var gymEntry = info.Kind == "Access";
        record.For(gymUserId, service);
        if (info.RequiresBooking)
        {
            return await SaveAsync(
                await scheduling.UseFacilityBookingAsync(gymUserId, service, attempt.LocationId, record.CheckedInAt, cancellationToken)
                    ? record.Allow(null, reentry: false, inGracePeriod: false, gymEntry: false)
                    : record.Deny(DenialReason.NoFacilityBooking),
                cancellationToken);
        }

        if (await EarlierTodayAsync(gymId, gymUserId, service, attempt.LocationId, record.CheckedInAt, cancellationToken) is { } earlier)
        {
            return await SaveAsync(record.Allow(earlier.MemberPlanId, reentry: true, earlier.InGracePeriod, gymEntry: gymEntry), cancellationToken);
        }

        var decision = await billing.RecordUsageAsync(gymUserId, service, attempt.LocationId, record.CheckedInAt, "checkin", record.Id, cancellationToken);
        return await SaveAsync(
            decision.Allowed
                ? record.Allow(decision.MemberPlanId, reentry: false, decision.InGracePeriod, decision.Remaining, gymEntry)
                : record.Deny(Map(decision.Denial)),
            cancellationToken);
    }

    private async Task<DenialReason?> PersonDenialAsync(Guid gymId, Guid gymUserId, CancellationToken cancellationToken)
    {
        var person = await tenancy.GetGymUserAsync(gymId, gymUserId, cancellationToken);
        if (person is not { Status: "Active" })
        {
            return DenialReason.AccountSuspended;
        }

        return await waivers.HasSignedAsync(gymId, gymUserId, cancellationToken) ? null : DenialReason.WaiverNotSigned;
    }

    /// <summary>
    /// The service named by the scan if it's an active Access or Facility service of the gym, else (nothing named) the
    /// first Access service.
    /// </summary>
    private async Task<ServiceInfo?> ServiceAsync(Guid? requested, CancellationToken cancellationToken)
    {
        if (requested is { } id)
        {
            return (await billing.GetServicesAsync(cancellationToken)).FirstOrDefault(s => s.Id == id && s.IsActive && s.Kind is "Access" or "Facility");
        }

        return (await billing.GetAccessServicesAsync(cancellationToken)).FirstOrDefault() is { } first
            ? new ServiceInfo(first.Id, first.Name, "Access", RequiresBooking: false, IsActive: true)
            : null;
    }

    private async Task<CheckInRecord?> EarlierTodayAsync(
        Guid gymId, Guid gymUserId, Guid serviceId, Guid locationId, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var zoneId = await tenancy.GetLocationTimeZoneAsync(gymId, locationId, cancellationToken) ?? "Europe/Skopje";
        var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        var local = TimeZoneInfo.ConvertTime(at, zone);
        var midnight = new DateTimeOffset(local.Date, zone.GetUtcOffset(local.Date)).ToUniversalTime();
        return await db.CheckIns
            .Where(c => c.GymUserId == gymUserId && c.ServiceId == serviceId && c.Result == CheckInResult.Allowed && c.CheckedInAt >= midnight)
            .OrderBy(c => c.CheckedInAt)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private async Task<CheckInRecord> SaveAsync(CheckInRecord record, CancellationToken cancellationToken)
    {
        db.CheckIns.Add(record);
        if (record.Method == CheckInMethod.Manual)
        {
            // Checked in by name, not by code (#182): who let whom in, allowed or not.
            audit.Record(db, new AuditRecord(
                AuditActions.ManualCheckIn, "CheckIn", record.Id,
                After: new { result = record.Result, denialReason = record.DenialReason },
                LocationId: record.LocationId, SubjectGymUserId: record.GymUserId));
        }

        await db.SaveChangesAsync(cancellationToken);
        return record;
    }

    private static DenialReason Map(UsageDenial? denial) => denial switch
    {
        UsageDenial.PaymentOverdue => DenialReason.PaymentOverdue,
        UsageDenial.MembershipFrozen => DenialReason.MembershipFrozen,
        UsageDenial.NotValidAtThisLocation => DenialReason.NotValidAtThisLocation,
        UsageDenial.AllowanceUsedUp => DenialReason.AllowanceUsedUp,
        _ => DenialReason.NoActiveMembership,
    };
}
