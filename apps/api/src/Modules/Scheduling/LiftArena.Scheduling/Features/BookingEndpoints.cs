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

internal sealed record BookingResponse(Guid Id, Guid ClassSessionId, BookingStatus Status, DateTimeOffset BookedAt, DateTimeOffset? CancelledAt, Guid? MemberPlanId)
{
    public static BookingResponse From(ClassBooking b) => new(b.Id, b.ClassSessionId, b.Status, b.BookedAt, b.CancelledAt, b.MemberPlanId);
}

/// <param name="CancelsFreeUntil">After this the class stays used if cancelled.</param>
internal sealed record MyBookingResponse(
    Guid Id, BookingStatus Status, DateTimeOffset BookedAt, Guid ClassSessionId, Guid ClassTypeId, string ClassName, string Color,
    Guid LocationId, string SpaceName, DateTimeOffset StartsAt, DateTimeOffset EndsAt, SessionStatus SessionStatus, DateTimeOffset CancelsFreeUntil);

internal sealed record RosterEntry(Guid BookingId, Guid GymUserId, string FirstName, string LastName, BookingStatus Status, DateTimeOffset BookedAt);

/// <summary>
/// Booking classes (#123, flow 5). A member books for themselves; the spot is taken with one atomic UPDATE (never more
/// bookings than spots, however many tap at once); Billing decides which plan pays and records the use with the
/// booking as reference. All of it in one transaction: a refusal by Billing gives the spot back. Cancelling before the
/// gym's cutoff is free (the class goes back to the plan); after it, the booking is a late cancellation.
/// </summary>
internal static class BookingEndpoints
{
    public const string UsageReference = "ClassBooking";

    public static void Map(RouteGroupBuilder gym)
    {
        gym.MapPost("/class-sessions/{id:guid}/bookings", BookAsync).WithName("BookClass").WithTags("Scheduling")
            .WithSummary("Book a class for yourself (Idempotency-Key required)").RequirePermission(Permissions.BookingsOwn)
            .WithIdempotency<SchedulingDbContext>()
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        gym.MapPost("/bookings/{id:guid}/cancel", CancelAsync).WithName("CancelBooking").WithTags("Scheduling")
            .WithSummary("Cancel a booking (your own, or anyone's at the desk)").RequirePermission(Permissions.BookingsOwn)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        gym.MapGet("/me/bookings", MineAsync).WithName("GetMyBookings").WithTags("Scheduling")
            .WithSummary("My class bookings from a day ago on (cancelled ones too)").RequirePermission(Permissions.BookingsOwn);

        gym.MapGet("/class-sessions/{id:guid}/bookings", RosterAsync).WithName("GetClassRoster").WithTags("Scheduling")
            .WithSummary("Who booked a class (the class's trainer, desk, Manager, Owner)").RequirePermission(Permissions.GymRead)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<Results<Created<BookingResponse>, ProblemHttpResult>> BookAsync(
        Guid id, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, IBillingApi billing, TimeProvider clock, CancellationToken cancellationToken)
    {
        var gymId = tenant.GymId!.Value;
        var me = tenant.GymUserId!.Value;
        var now = clock.GetUtcNow();
        if (await db.ClassSessions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.Status == SessionStatus.Scheduled, cancellationToken) is not { } session)
        {
            return SchedulingErrors.SessionNotFound.ToProblem();
        }

        var rules = await tenancy.GetBookingRulesAsync(gymId, cancellationToken);
        if (BookingWindow.CheckBooking(session.StartsAt, now, rules) is { } closed)
        {
            return closed.ToProblem();
        }

        var restrictions = await db.BookingRestrictions.AsNoTracking().Where(r => r.GymUserId == me && r.LiftedAt == null && r.EndsAt > now).ToListAsync(cancellationToken);
        if (restrictions.FirstOrDefault(r => r.IsActiveAt(now)) is { } block)
        {
            return Problem(SchedulingErrors.BookingBlocked, ("until", block.EndsAt));
        }

        if (await db.ClassBookings.AnyAsync(b => b.ClassSessionId == id && b.GymUserId == me && b.Status == BookingStatus.Booked, cancellationToken))
        {
            return SchedulingErrors.AlreadyBooked.ToProblem();
        }

        var serviceId = await db.ClassTypes.Where(t => t.Id == session.ClassTypeId).Select(t => t.ServiceId).SingleAsync(cancellationToken);

        // Read-only first: a member without a plan learns why without taking (and giving back) a spot.
        var check = await billing.CanUseAsync(me, serviceId, session.LocationId, session.StartsAt, cancellationToken);
        if (!check.Allowed)
        {
            return Problem(SchedulingErrors.NotCovered, ("reason", check.Denial?.ToString()));
        }

        var (booking, error, reason) = await TakeSpotAsync(db, billing, session, serviceId, me, now, cancellationToken);
        if (booking is null)
        {
            return reason is null ? error!.ToProblem() : Problem(error!, ("reason", reason));
        }

        return TypedResults.Created($"/api/v1/gyms/{gymId}/bookings/{booking.Id}", BookingResponse.From(booking));
    }

    private static async Task<Results<Ok<BookingResponse>, ProblemHttpResult>> CancelAsync(
        Guid id, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, IBillingApi billing, TimeProvider clock, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (await db.ClassBookings.FirstOrDefaultAsync(b => b.Id == id, cancellationToken) is not { } booking
            || (booking.GymUserId != tenant.GymUserId && !tenant.HasPermission(Permissions.BookingsManage)))
        {
            return SchedulingErrors.BookingNotFound.ToProblem(); // someone else's booking doesn't exist for a member
        }

        var session = await db.ClassSessions.SingleAsync(x => x.Id == booking.ClassSessionId, cancellationToken);
        if (booking.Status != BookingStatus.Booked || session.StartsAt <= now)
        {
            return SchedulingErrors.BookingNotActive.ToProblem();
        }

        var inTime = BookingWindow.CancelsInTime(session.StartsAt, now, await tenancy.GetBookingRulesAsync(tenant.GymId!.Value, cancellationToken));
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            booking.Cancel(inTime, now);
            await db.SaveChangesAsync(cancellationToken);
            await db.ClassSessions.Where(x => x.Id == session.Id && x.BookedCount > 0)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.BookedCount, x => x.BookedCount - 1), cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        if (inTime)
        {
            await RefundAsync(db, billing, session, [booking], now, cancellationToken);
        }

        await Waitlist.FillFreedSpotsAsync(db, tenancy, billing, session.Id, now, cancellationToken); // the freed spot goes to the waitlist
        return TypedResults.Ok(BookingResponse.From(booking));
    }

    private static async Task<Ok<List<MyBookingResponse>>> MineAsync(ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, TimeProvider clock, CancellationToken cancellationToken)
    {
        var me = tenant.GymUserId!.Value;
        var since = clock.GetUtcNow().AddDays(-1);
        var rules = await tenancy.GetBookingRulesAsync(tenant.GymId!.Value, cancellationToken);
        var rows = await (
            from b in db.ClassBookings.AsNoTracking()
            join s in db.ClassSessions.AsNoTracking() on b.ClassSessionId equals s.Id
            join t in db.ClassTypes.AsNoTracking() on s.ClassTypeId equals t.Id
            join sp in db.Spaces.AsNoTracking() on s.SpaceId equals sp.Id
            where b.GymUserId == me && s.EndsAt > since
            orderby s.StartsAt
            select new { b, s, t.Name, t.Color, Space = sp.Name }).ToListAsync(cancellationToken);
        return TypedResults.Ok(rows.Select(r => new MyBookingResponse(
            r.b.Id, r.b.Status, r.b.BookedAt, r.s.Id, r.s.ClassTypeId, r.Name, r.Color, r.s.LocationId, r.Space, r.s.StartsAt, r.s.EndsAt, r.s.Status,
            r.s.StartsAt.AddHours(-rules.CancellationCutoffHours))).ToList());
    }

    private static async Task<Results<Ok<List<RosterEntry>>, ProblemHttpResult>> RosterAsync(
        Guid id, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, IIdentityApi identity, CancellationToken cancellationToken)
    {
        if (await db.ClassSessions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken) is not { } session || !Attendance.MayManage(tenant, session))
        {
            return SchedulingErrors.SessionNotFound.ToProblem();
        }

        var bookings = await db.ClassBookings.AsNoTracking().Where(b => b.ClassSessionId == id).OrderBy(b => b.BookedAt).ToListAsync(cancellationToken);
        var people = (await tenancy.GetGymUsersAsync(tenant.GymId!.Value, [.. bookings.Select(b => b.GymUserId)], cancellationToken)).ToDictionary(p => p.Id, p => p.UserId);
        var contacts = (await identity.GetContactsAsync([.. people.Values], cancellationToken)).ToDictionary(c => c.UserId);
        return TypedResults.Ok(bookings.Select(b =>
        {
            var contact = people.TryGetValue(b.GymUserId, out var userId) ? contacts.GetValueOrDefault(userId) : null;
            return new RosterEntry(b.Id, b.GymUserId, contact?.FirstName ?? "", contact?.LastName ?? "", b.Status, b.BookedAt);
        }).ToList());
    }

    /// <summary>
    /// The one way a spot becomes a booking (booking, waitlist auto-booking, claiming): in one transaction the spot is
    /// taken with one atomic UPDATE (never more than the capacity), the booking row saved (one active per person), and
    /// Billing records the use with the booking as reference. A Billing refusal rolls the spot back; a failed commit
    /// gives the use back.
    /// </summary>
    /// <returns>The booking, or the error (and Billing's denial reason for <c>not_covered</c>).</returns>
    public static async Task<(ClassBooking? Booking, Error? Error, string? Reason)> TakeSpotAsync(
        SchedulingDbContext db, IBillingApi billing, ClassSession session, Guid serviceId, Guid gymUserId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var taken = await db.ClassSessions
            .Where(x => x.Id == session.Id && x.Status == SessionStatus.Scheduled && x.BookedCount < x.Capacity)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.BookedCount, x => x.BookedCount + 1), cancellationToken);
        if (taken == 0)
        {
            return (null, SchedulingErrors.ClassFull, null); // rolled back when the transaction is disposed
        }

        var booking = ClassBooking.Book(session, gymUserId, now);
        db.ClassBookings.Add(booking);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.Entry(booking).State = EntityState.Detached;
            return (null, SchedulingErrors.AlreadyBooked, null); // a double tap that raced past the caller's check
        }

        var decision = await billing.RecordUsageAsync(gymUserId, serviceId, session.LocationId, session.StartsAt, UsageReference, booking.Id, cancellationToken);
        if (!decision.Allowed)
        {
            db.Entry(booking).State = EntityState.Detached;
            return (null, SchedulingErrors.NotCovered, decision.Denial?.ToString()); // e.g. the last class used meanwhile
        }

        booking.PaidBy(decision.MemberPlanId!.Value, session);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            // Billing already counted the use in its own transaction: give it back, so a failed booking costs nothing.
            await billing.RefundUsageAsync(decision.MemberPlanId!.Value, serviceId, UsageReference, booking.Id, now, CancellationToken.None);
            throw;
        }

        return (booking, null, null);
    }

    /// <summary>Gives the class back to each booking's plan (Billing does it once per booking, so a retry is harmless).</summary>
    public static async Task RefundAsync(SchedulingDbContext db, IBillingApi billing, ClassSession session, IEnumerable<ClassBooking> bookings, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var serviceId = await db.ClassTypes.Where(t => t.Id == session.ClassTypeId).Select(t => t.ServiceId).SingleAsync(cancellationToken);
        foreach (var booking in bookings.Where(b => b.MemberPlanId is not null))
        {
            await billing.RefundUsageAsync(booking.MemberPlanId!.Value, serviceId, UsageReference, booking.Id, now, cancellationToken);
        }
    }

    public static ProblemHttpResult Problem(Error error, (string Key, object? Value) extension) =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: error.Message,
            extensions: new Dictionary<string, object?> { ["code"] = error.Code, [extension.Key] = extension.Value });
}
