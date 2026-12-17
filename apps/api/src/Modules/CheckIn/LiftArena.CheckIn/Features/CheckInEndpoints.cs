using LiftArena.Billing.Contracts;
using LiftArena.CheckIn.Domain;
using LiftArena.CheckIn.Persistence;
using LiftArena.Identity.Contracts;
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

/// <param name="ServiceId">Optional: which Access service (e.g. pool); the gym's first Access service when left out.</param>
internal sealed record ScanRequest(string Code, Guid LocationId, Guid? ServiceId);

internal sealed record ManualCheckInRequest(Guid GymUserId, Guid LocationId, Guid? ServiceId);

internal sealed record CheckInStatusResponse(bool CanEnter, DenialReason? DenialReason, bool InGracePeriod);

/// <param name="Kind">"Access" or "Facility".</param>
/// <param name="RequiresBooking">Facility booked in slots: the person's booking is the ticket at the door.</param>
internal sealed record CheckInServiceResponse(Guid Id, string Name, string Kind, bool RequiresBooking);

internal sealed record OccupancyResponse(Guid LocationId, int PeopleIn, int WindowMinutes);

internal sealed record GymOccupancyResponse(bool Shown, IReadOnlyList<OccupancyResponse> Locations);

internal sealed record CheckInPage(IReadOnlyList<CheckInResponse> Items, Guid? NextCursor);

/// <summary>
/// The front desk's side of check-in (#41, #43): scanning (camera or a USB scanner typing the code), checking someone in by
/// name, a status card before doing so, the feed, and occupancy. A denied scan is a normal answer (200 with the reason),
/// not an error: the desk shows red and the reason. Staff act only at their own locations.
/// </summary>
internal static class CheckInEndpoints
{
    private static readonly Error CodeMissing = Error.Validation("checkin.code_required", "Scan or type the code.");

    public static void Map(RouteGroupBuilder gym)
    {
        gym.MapPost("/checkins/scan", ScanAsync).WithName("ScanCheckIn").WithTags("Check-in")
            .WithSummary("Check a member in from their QR code (desk camera or USB scanner)").RequirePermission(Permissions.CheckInsScan)
            .RequireRateLimiting(RateLimitPolicies.Scan).ProducesProblem(StatusCodes.Status404NotFound);

        gym.MapPost("/checkins/manual", ManualAsync).WithName("ManualCheckIn").WithTags("Check-in")
            .WithSummary("Check a member in by name (dead phone); recorded as manual, with who did it").RequirePermission(Permissions.CheckInsScan)
            .ProducesProblem(StatusCodes.Status404NotFound);

        gym.MapGet("/members/{gymUserId:guid}/checkin-status", StatusAsync).WithName("GetMemberCheckInStatus").WithTags("Check-in")
            .WithSummary("Would this member be let in here now? (nothing is recorded)").RequirePermission(Permissions.CheckInsScan)
            .ProducesProblem(StatusCodes.Status404NotFound);

        gym.MapGet("/checkins", ListAsync).WithName("ListCheckIns").WithTags("Check-in")
            .WithSummary("Recent check-ins at a location, newest first (cursor)").RequirePermission(Permissions.CheckInsScan)
            .ProducesProblem(StatusCodes.Status404NotFound);

        gym.MapGet("/locations/{locationId:guid}/occupancy", OccupancyAsync).WithName("GetOccupancy").WithTags("Check-in")
            .WithSummary("People in now: check-ins within the gym's auto check-out time").RequirePermission(Permissions.CheckInsScan)
            .ProducesProblem(StatusCodes.Status404NotFound);

        gym.MapGet("/occupancy", GymOccupancyAsync).WithName("GetGymOccupancy").WithTags("Check-in")
            .WithSummary("People in now at each open location, for the member app (#170); empty when the gym hides it from members")
            .RequirePermission(Permissions.OwnPlansRead);

        gym.MapGet("/checkins/services", ServicesAsync).WithName("GetCheckInServices").WithTags("Check-in")
            .WithSummary("Access services a scan can check (the first one is the default)").RequirePermission(Permissions.CheckInsScan);
    }

    private static async Task<Results<Ok<CheckInResponse>, ProblemHttpResult>> ScanAsync(
        ScanRequest request, ITenantContext tenant, ITenancyApi tenancy, IIdentityApi identity, CheckInGate gate, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Code))
        {
            return CodeMissing.ToProblem();
        }

        if (await LocationProblemAsync(request.LocationId, tenant, tenancy, cancellationToken) is { } problem)
        {
            return problem;
        }

        var attempt = new Attempt(CheckInMethod.QrFrontDesk, request.LocationId, request.ServiceId, tenant.GymUserId, null);
        var scan = await gate.ScanAsync(request.Code, attempt, cancellationToken);
        return TypedResults.Ok(await CheckInViews.ScanAsync(tenant.GymId!.Value, scan, tenancy, identity, cancellationToken));
    }

    private static async Task<Results<Ok<CheckInResponse>, ProblemHttpResult>> ManualAsync(
        ManualCheckInRequest request, ITenantContext tenant, ITenancyApi tenancy, IIdentityApi identity, CheckInGate gate, CancellationToken cancellationToken)
    {
        if (await LocationProblemAsync(request.LocationId, tenant, tenancy, cancellationToken) is { } problem)
        {
            return problem;
        }

        var attempt = new Attempt(CheckInMethod.Manual, request.LocationId, request.ServiceId, tenant.GymUserId, null);
        if (await gate.ManualAsync(request.GymUserId, attempt, cancellationToken) is not { } record)
        {
            return MemberNotFound.ToProblem();
        }

        return TypedResults.Ok(await CheckInViews.OneAsync(record, tenancy, identity, cancellationToken));
    }

    private static async Task<Results<Ok<CheckInStatusResponse>, ProblemHttpResult>> StatusAsync(
        Guid gymUserId, Guid locationId, Guid? serviceId, ITenantContext tenant, ITenancyApi tenancy, CheckInGate gate, CancellationToken cancellationToken)
    {
        if (await LocationProblemAsync(locationId, tenant, tenancy, cancellationToken) is { } problem)
        {
            return problem;
        }

        if (await tenancy.GetGymUserAsync(tenant.GymId!.Value, gymUserId, cancellationToken) is null)
        {
            return MemberNotFound.ToProblem();
        }

        var (denial, grace) = await gate.PreviewAsync(gymUserId, locationId, serviceId, cancellationToken);
        return TypedResults.Ok(new CheckInStatusResponse(denial is null, denial, grace));
    }

    private static async Task<Results<Ok<CheckInPage>, ProblemHttpResult>> ListAsync(
        Guid locationId, Guid? cursor, int? limit, ITenantContext tenant, ITenancyApi tenancy, IIdentityApi identity, CheckInDbContext db,
        CancellationToken cancellationToken)
    {
        if (await LocationProblemAsync(locationId, tenant, tenancy, cancellationToken) is { } problem)
        {
            return problem;
        }

        // UUID v7 IDs grow with time, so "older than the cursor" is "smaller ID": a stable cursor without a timestamp tie.
        var take = Math.Clamp(limit ?? 20, 1, 100);
        var query = db.CheckIns.Where(c => c.LocationId == locationId);
        if (cursor is { } before)
        {
            query = query.Where(c => c.Id.CompareTo(before) < 0);
        }

        var rows = await query.OrderByDescending(c => c.Id).Take(take + 1).ToListAsync(cancellationToken);
        var page = rows.Take(take).ToList();
        var items = await CheckInViews.ManyAsync(tenant.GymId!.Value, page, tenancy, identity, cancellationToken);
        return TypedResults.Ok(new CheckInPage(items, rows.Count > take ? page[^1].Id : null));
    }

    private static async Task<Ok<GymOccupancyResponse>> GymOccupancyAsync(
        ITenantContext tenant, ITenancyApi tenancy, CheckInDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        var gymId = tenant.GymId!.Value;
        if (!tenant.HasPermission(Permissions.CheckInsScan) && !await tenancy.ShowsOccupancyToMembersAsync(gymId, cancellationToken))
        {
            return TypedResults.Ok(new GymOccupancyResponse(false, []));
        }

        var locations = await tenancy.GetActiveLocationIdsAsync(gymId, cancellationToken);
        var minutes = await tenancy.GetAutoCheckoutMinutesAsync(gymId, cancellationToken);
        var since = clock.GetUtcNow().AddMinutes(-minutes);
        var counts = await db.CheckIns
            .Where(c => locations.Contains(c.LocationId) && c.Result == CheckInResult.Allowed && c.CheckedInAt >= since)
            .GroupBy(c => c.LocationId)
            .Select(g => new { LocationId = g.Key, People = g.Select(c => c.GymUserId).Distinct().Count() })
            .ToDictionaryAsync(x => x.LocationId, x => x.People, cancellationToken);
        return TypedResults.Ok(new GymOccupancyResponse(
            true, [.. locations.Select(id => new OccupancyResponse(id, counts.GetValueOrDefault(id), minutes))]));
    }

    private static async Task<Results<Ok<OccupancyResponse>, ProblemHttpResult>> OccupancyAsync(
        Guid locationId, ITenantContext tenant, ITenancyApi tenancy, CheckInDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (await LocationProblemAsync(locationId, tenant, tenancy, cancellationToken) is { } problem)
        {
            return problem;
        }

        // No check-out (ADR 0006): someone counts as in for AutoCheckoutMinutes after their last entry. Estimated, not stored.
        var minutes = await tenancy.GetAutoCheckoutMinutesAsync(tenant.GymId!.Value, cancellationToken);
        var since = clock.GetUtcNow().AddMinutes(-minutes);
        var people = await db.CheckIns
            .Where(c => c.LocationId == locationId && c.Result == CheckInResult.Allowed && c.CheckedInAt >= since)
            .Select(c => c.GymUserId).Distinct().CountAsync(cancellationToken);
        return TypedResults.Ok(new OccupancyResponse(locationId, people, minutes));
    }

    /// <summary>What a scan can be for: Access services (the entrance, pool) and Facility services (sauna door, #127).</summary>
    private static async Task<Ok<List<CheckInServiceResponse>>> ServicesAsync(IBillingApi billing, CancellationToken cancellationToken) =>
        TypedResults.Ok((await billing.GetServicesAsync(cancellationToken))
            .Where(s => s.IsActive && s.Kind is "Access" or "Facility")
            .OrderBy(s => s.Kind == "Access" ? 0 : 1).ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(s => new CheckInServiceResponse(s.Id, s.Name, s.Kind, s.RequiresBooking)).ToList());

    private static readonly Error MemberNotFound = Error.NotFound("tenancy.member_not_found", "No such member at this gym.");

    private static readonly Error LocationNotFound = Error.NotFound("tenancy.location_not_found", "No such location at this gym.");

    /// <summary>An open location of this gym where the caller works (Owners: all).</summary>
    private static async Task<ProblemHttpResult?> LocationProblemAsync(Guid locationId, ITenantContext tenant, ITenancyApi tenancy, CancellationToken cancellationToken)
    {
        if (!(await tenancy.GetActiveLocationIdsAsync(tenant.GymId!.Value, cancellationToken)).Contains(locationId))
        {
            return LocationNotFound.ToProblem();
        }

        return tenant.CanActAt(locationId) ? null : AccessErrors.Forbidden.ToProblem();
    }
}
