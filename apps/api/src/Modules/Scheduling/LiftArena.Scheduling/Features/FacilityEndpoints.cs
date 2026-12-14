using LiftArena.Billing.Contracts;
using LiftArena.Identity.Contracts;
using LiftArena.Scheduling.Domain;
using LiftArena.Scheduling.Persistence;
using LiftArena.SharedKernel.Authorization;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.SharedKernel.Web;
using LiftArena.Tenancy.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LiftArena.Scheduling.Features;

/// <param name="RequiresBooking">Booked in slots; otherwise walk-in (scan at the door or the desk records the visit).</param>
internal sealed record FacilityResponse(
    Guid SpaceId, string Name, Guid LocationId, Guid ServiceId, string ServiceName, bool RequiresBooking, int? SlotMinutes, int? SlotCapacity);

internal sealed record FacilitySlotResponse(DateTimeOffset StartsAt, DateTimeOffset EndsAt, int Capacity, int Booked, bool BookedByMe);

internal sealed record BookFacilityRequest(DateTimeOffset StartsAt);

internal sealed record FacilityBookingResponse(
    Guid Id, Guid SpaceId, string SpaceName, Guid LocationId, Guid GymUserId, string FirstName, string LastName, DateTimeOffset StartsAt,
    DateTimeOffset EndsAt, FacilityBookingStatus Status, DateTimeOffset CancelsFreeUntil);

/// <summary>
/// Facilities (#127: sauna, courts). Spaces tied to a Facility service are listed for members; those booked in slots
/// offer the location's opening hours cut by the space's slot length. A place is taken like a class spot (one atomic
/// UPDATE on the slot's counter), paid through CanUse with the booking as reference, all in one transaction; cancelling
/// follows the class rules. At the door the scan uses the booking (Check-in asks ISchedulingApi.UseFacilityBookingAsync).
/// </summary>
internal static class FacilityEndpoints
{
    public const string UsageReference = "FacilityBooking";

    public static void Map(RouteGroupBuilder gym)
    {
        gym.MapGet("/facilities", ListAsync).WithName("GetFacilities").WithTags("Scheduling")
            .WithSummary("The gym's facilities (spaces with a Facility service), booked or walk-in").RequirePermission(Permissions.ScheduleRead);

        gym.MapGet("/spaces/{id:guid}/slots", SlotsAsync).WithName("GetFacilitySlots").WithTags("Scheduling")
            .WithSummary("A facility's slots on a local date, with places left").RequirePermission(Permissions.ScheduleRead)
            .ProducesProblem(StatusCodes.Status404NotFound);

        gym.MapPost("/spaces/{id:guid}/bookings", BookAsync).WithName("BookFacility").WithTags("Scheduling")
            .WithSummary("Book a facility slot for yourself (Idempotency-Key required)").RequirePermission(Permissions.BookingsOwn)
            .WithIdempotency<SchedulingDbContext>()
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        gym.MapPost("/facility-bookings/{id:guid}/cancel", CancelAsync).WithName("CancelFacilityBooking").WithTags("Scheduling")
            .WithSummary("Cancel a facility booking (your own, or anyone's at the desk)").RequirePermission(Permissions.BookingsOwn)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        gym.MapGet("/me/facility-bookings", MineAsync).WithName("GetMyFacilityBookings").WithTags("Scheduling")
            .WithSummary("My facility bookings from a day ago on").RequirePermission(Permissions.BookingsOwn);

        gym.MapGet("/facility-bookings", DayAsync).WithName("GetFacilityBookings").WithTags("Scheduling")
            .WithSummary("Who booked a facility on a local date (desk, Manager, Owner)").RequirePermission(Permissions.BookingsManage)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<Ok<List<FacilityResponse>>> ListAsync(SchedulingDbContext db, IBillingApi billing, CancellationToken cancellationToken)
    {
        var services = (await billing.GetServicesAsync(cancellationToken)).Where(s => s is { IsActive: true, Kind: "Facility" }).ToDictionary(s => s.Id);
        var spaces = await db.Spaces.AsNoTracking().Where(s => s.IsActive && s.ServiceId != null).OrderBy(s => s.Name).ToListAsync(cancellationToken);
        return TypedResults.Ok(spaces.Where(s => services.ContainsKey(s.ServiceId!.Value)).Select(s =>
        {
            var service = services[s.ServiceId!.Value];
            return new FacilityResponse(s.Id, s.Name, s.LocationId, service.Id, service.Name, service.RequiresBooking, s.SlotMinutes, s.SlotCapacity);
        }).ToList());
    }

    private static async Task<Results<Ok<List<FacilitySlotResponse>>, ProblemHttpResult>> SlotsAsync(
        Guid id, DateOnly date, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, IBillingApi billing, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        if (await BookableAsync(db, billing, id, cancellationToken) is not { } space)
        {
            return SchedulingErrors.FacilityNotFound.ToProblem();
        }

        var times = await SlotTimesAsync(tenancy, tenant.GymId!.Value, space, date, clock.GetUtcNow(), cancellationToken);
        var from = times.FirstOrDefault()?.StartsAt ?? DateTimeOffset.MaxValue;
        var counters = await db.FacilitySlots.AsNoTracking().Where(s => s.SpaceId == id && s.StartsAt >= from).ToDictionaryAsync(s => s.StartsAt, cancellationToken);
        var mine = await db.FacilityBookings.AsNoTracking()
            .Where(b => b.SpaceId == id && b.GymUserId == tenant.GymUserId && b.Status == FacilityBookingStatus.Booked && b.StartsAt >= from)
            .Select(b => b.StartsAt).ToListAsync(cancellationToken);
        var capacity = space.SlotCapacity ?? space.Capacity;
        return TypedResults.Ok(times.Select(t =>
        {
            var counter = counters.GetValueOrDefault(t.StartsAt);
            return new FacilitySlotResponse(t.StartsAt, t.EndsAt, counter?.Capacity ?? capacity, counter?.BookedCount ?? 0, mine.Contains(t.StartsAt));
        }).ToList());
    }

    private static async Task<Results<Created<FacilityBookingResponse>, ProblemHttpResult>> BookAsync(
        Guid id, BookFacilityRequest request, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, IBillingApi billing, IIdentityApi identity,
        TimeProvider clock, CancellationToken cancellationToken)
    {
        var gymId = tenant.GymId!.Value;
        var me = tenant.GymUserId!.Value;
        var now = clock.GetUtcNow();
        if (await BookableAsync(db, billing, id, cancellationToken) is not { } space)
        {
            return SchedulingErrors.FacilityNotFound.ToProblem();
        }

        // Only an offered slot: the same calculation the member chose from (a day either side covers local vs UTC dates).
        var startsAt = request.StartsAt.ToUniversalTime();
        var day = DateOnly.FromDateTime(startsAt.UtcDateTime);
        FacilitySlotTime? time = null;
        for (var d = day.AddDays(-1); d <= day.AddDays(1) && time is null; d = d.AddDays(1))
        {
            time = (await SlotTimesAsync(tenancy, gymId, space, d, now, cancellationToken)).FirstOrDefault(t => t.StartsAt == startsAt);
        }

        if (time is null)
        {
            return SchedulingErrors.SlotUnavailable.ToProblem();
        }

        var restrictions = await db.BookingRestrictions.AsNoTracking().Where(r => r.GymUserId == me && r.LiftedAt == null && r.EndsAt > now).ToListAsync(cancellationToken);
        if (restrictions.FirstOrDefault(r => r.IsActiveAt(now)) is { } block)
        {
            return BookingEndpoints.Problem(SchedulingErrors.BookingBlocked, ("until", block.EndsAt));
        }

        var check = await billing.CanUseAsync(me, space.ServiceId!.Value, space.LocationId, startsAt, cancellationToken);
        if (!check.Allowed)
        {
            return BookingEndpoints.Problem(SchedulingErrors.NotCovered, ("reason", check.Denial?.ToString()));
        }

        var slot = await SlotAsync(db, space, time, cancellationToken);
        FacilityBooking booking;
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            var taken = await db.FacilitySlots.Where(s => s.Id == slot.Id && s.BookedCount < s.Capacity)
                .ExecuteUpdateAsync(set => set.SetProperty(s => s.BookedCount, s => s.BookedCount + 1), cancellationToken);
            if (taken == 0)
            {
                return SchedulingErrors.SlotFull.ToProblem();
            }

            booking = FacilityBooking.Book(slot, me, now);
            db.FacilityBookings.Add(booking);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                db.Entry(booking).State = EntityState.Detached;
                return SchedulingErrors.AlreadyBookedSlot.ToProblem();
            }

            var decision = await billing.RecordUsageAsync(me, space.ServiceId!.Value, space.LocationId, startsAt, UsageReference, booking.Id, cancellationToken);
            if (!decision.Allowed)
            {
                db.Entry(booking).State = EntityState.Detached;
                return BookingEndpoints.Problem(SchedulingErrors.NotCovered, ("reason", decision.Denial?.ToString()));
            }

            booking.PaidBy(decision.MemberPlanId!.Value);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch
            {
                await billing.RefundUsageAsync(decision.MemberPlanId!.Value, space.ServiceId!.Value, UsageReference, booking.Id, now, CancellationToken.None);
                throw;
            }
        }

        var rules = await tenancy.GetBookingRulesAsync(gymId, cancellationToken);
        return TypedResults.Created($"/api/v1/gyms/{gymId}/facility-bookings/{booking.Id}",
            (await ToResponsesAsync(db, [booking], tenant, tenancy, identity, rules, cancellationToken))[0]);
    }

    private static async Task<Results<Ok<FacilityBookingResponse>, ProblemHttpResult>> CancelAsync(
        Guid id, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, IBillingApi billing, IIdentityApi identity, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (await db.FacilityBookings.FirstOrDefaultAsync(b => b.Id == id, cancellationToken) is not { } booking
            || (booking.GymUserId != tenant.GymUserId && !tenant.HasPermission(Permissions.BookingsManage)))
        {
            return SchedulingErrors.FacilityBookingNotFound.ToProblem();
        }

        if (booking.Status != FacilityBookingStatus.Booked || booking.StartsAt <= now)
        {
            return SchedulingErrors.BookingNotActive.ToProblem();
        }

        var rules = await tenancy.GetBookingRulesAsync(tenant.GymId!.Value, cancellationToken);
        var inTime = booking.GymUserId != tenant.GymUserId || BookingWindow.CancelsInTime(booking.StartsAt, now, rules); // the desk cancelling refunds
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            booking.Cancel(inTime, now);
            await db.SaveChangesAsync(cancellationToken);
            await db.FacilitySlots.Where(s => s.Id == booking.SlotId && s.BookedCount > 0)
                .ExecuteUpdateAsync(set => set.SetProperty(s => s.BookedCount, s => s.BookedCount - 1), cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        if (inTime && booking.MemberPlanId is { } plan)
        {
            var serviceId = await db.Spaces.Where(s => s.Id == booking.SpaceId).Select(s => s.ServiceId!.Value).SingleAsync(cancellationToken);
            await billing.RefundUsageAsync(plan, serviceId, UsageReference, booking.Id, now, cancellationToken);
        }

        return TypedResults.Ok((await ToResponsesAsync(db, [booking], tenant, tenancy, identity, rules, cancellationToken))[0]);
    }

    private static async Task<Ok<List<FacilityBookingResponse>>> MineAsync(
        ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, IIdentityApi identity, TimeProvider clock, CancellationToken cancellationToken)
    {
        var since = clock.GetUtcNow().AddDays(-1);
        var rows = await db.FacilityBookings.AsNoTracking().Where(b => b.GymUserId == tenant.GymUserId && b.EndsAt > since).OrderBy(b => b.StartsAt).ToListAsync(cancellationToken);
        var rules = await tenancy.GetBookingRulesAsync(tenant.GymId!.Value, cancellationToken);
        return TypedResults.Ok(await ToResponsesAsync(db, rows, tenant, tenancy, identity, rules, cancellationToken));
    }

    private static async Task<Results<Ok<List<FacilityBookingResponse>>, ProblemHttpResult>> DayAsync(
        Guid spaceId, DateOnly date, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, IIdentityApi identity, CancellationToken cancellationToken)
    {
        if (await db.Spaces.AsNoTracking().FirstOrDefaultAsync(s => s.Id == spaceId, cancellationToken) is not { } space)
        {
            return SchedulingErrors.FacilityNotFound.ToProblem();
        }

        var zone = TimeZoneInfo.FindSystemTimeZoneById(await tenancy.GetLocationTimeZoneAsync(tenant.GymId!.Value, space.LocationId, cancellationToken) ?? "Europe/Skopje");
        var from = SessionCalendar.ToUtc(date.ToDateTime(TimeOnly.MinValue), zone);
        var to = SessionCalendar.ToUtc(date.AddDays(1).ToDateTime(TimeOnly.MinValue), zone);
        var rows = await db.FacilityBookings.AsNoTracking()
            .Where(b => b.SpaceId == spaceId && b.StartsAt >= from && b.StartsAt < to && b.Status != FacilityBookingStatus.Cancelled)
            .OrderBy(b => b.StartsAt).ToListAsync(cancellationToken);
        var rules = await tenancy.GetBookingRulesAsync(tenant.GymId!.Value, cancellationToken);
        return TypedResults.Ok(await ToResponsesAsync(db, rows, tenant, tenancy, identity, rules, cancellationToken));
    }

    // ---------- shared ----------

    /// <summary>An active space of an active Facility service booked in slots, with slot settings; else null.</summary>
    private static async Task<Space?> BookableAsync(SchedulingDbContext db, IBillingApi billing, Guid spaceId, CancellationToken cancellationToken)
    {
        var space = await db.Spaces.AsNoTracking().FirstOrDefaultAsync(s => s.Id == spaceId && s.IsActive && s.ServiceId != null && s.SlotMinutes != null, cancellationToken);
        if (space is null)
        {
            return null;
        }

        var service = (await billing.GetServicesAsync(cancellationToken)).FirstOrDefault(s => s.Id == space.ServiceId);
        return service is { IsActive: true, Kind: "Facility", RequiresBooking: true } ? space : null;
    }

    private static async Task<List<FacilitySlotTime>> SlotTimesAsync(
        ITenancyApi tenancy, Guid gymId, Space space, DateOnly date, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(await tenancy.GetLocationTimeZoneAsync(gymId, space.LocationId, cancellationToken) ?? "Europe/Skopje");
        var hours = await tenancy.GetOpeningHoursAsync(gymId, space.LocationId, cancellationToken);
        var rules = await tenancy.GetBookingRulesAsync(gymId, cancellationToken);
        return FacilitySlots.OfDay(hours, date, space.SlotMinutes!.Value, zone, now, rules);
    }

    /// <summary>The slot's counter row, created by whoever books it first (a racing second creator reads the first one's row).</summary>
    private static async Task<FacilitySlot> SlotAsync(SchedulingDbContext db, Space space, FacilitySlotTime time, CancellationToken cancellationToken)
    {
        if (await db.FacilitySlots.AsNoTracking().FirstOrDefaultAsync(s => s.SpaceId == space.Id && s.StartsAt == time.StartsAt, cancellationToken) is { } existing)
        {
            return existing;
        }

        var slot = FacilitySlot.For(space, time.StartsAt, time.EndsAt);
        db.FacilitySlots.Add(slot);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            db.Entry(slot).State = EntityState.Detached; // counted only with the atomic UPDATE from here on
            return slot;
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.Entry(slot).State = EntityState.Detached;
            return await db.FacilitySlots.AsNoTracking().SingleAsync(s => s.SpaceId == space.Id && s.StartsAt == time.StartsAt, cancellationToken);
        }
    }

    private static async Task<List<FacilityBookingResponse>> ToResponsesAsync(
        SchedulingDbContext db, IReadOnlyList<FacilityBooking> rows, ITenantContext tenant, ITenancyApi tenancy, IIdentityApi identity, BookingRules rules,
        CancellationToken cancellationToken)
    {
        var spaceIds = rows.Select(r => r.SpaceId).Distinct().ToList();
        var spaces = await db.Spaces.AsNoTracking().Where(s => spaceIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, cancellationToken);
        var people = (await tenancy.GetGymUsersAsync(tenant.GymId!.Value, [.. rows.Select(r => r.GymUserId).Distinct()], cancellationToken)).ToDictionary(p => p.Id, p => p.UserId);
        var contacts = (await identity.GetContactsAsync([.. people.Values], cancellationToken)).ToDictionary(c => c.UserId);
        return [.. rows.Select(b =>
        {
            var contact = people.TryGetValue(b.GymUserId, out var userId) ? contacts.GetValueOrDefault(userId) : null;
            var space = spaces.GetValueOrDefault(b.SpaceId);
            return new FacilityBookingResponse(
                b.Id, b.SpaceId, space?.Name ?? "", space?.LocationId ?? Guid.Empty, b.GymUserId, contact?.FirstName ?? "", contact?.LastName ?? "",
                b.StartsAt, b.EndsAt, b.Status, b.StartsAt.AddHours(-rules.CancellationCutoffHours));
        })];
    }
}
