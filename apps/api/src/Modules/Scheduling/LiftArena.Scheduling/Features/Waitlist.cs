using LiftArena.Billing.Contracts;
using LiftArena.Scheduling.Domain;
using LiftArena.Scheduling.Persistence;
using LiftArena.SharedKernel.Authorization;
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

/// <param name="Position">1 = next in line (counted among people still waiting).</param>
/// <param name="CanClaim">A spot is free and it's past the automatic-booking time: claim it.</param>
internal sealed record WaitlistResponse(Guid Id, Guid ClassSessionId, WaitlistStatus Status, DateTimeOffset JoinedAt, int Position, bool CanClaim, Guid? BookingId);

/// <summary>
/// The waitlist of a full class (#124). People join while the class is full; a freed spot goes to the first person
/// automatically (booked and paid like any booking) until <c>WaitlistPromotionCutoffHours</c> before the class; after
/// that, everyone waiting is told and the first to claim it gets it, decided by the same atomic spot statement as booking.
/// </summary>
internal static class Waitlist
{
    public static void Map(RouteGroupBuilder gym)
    {
        gym.MapPost("/class-sessions/{id:guid}/waitlist", JoinAsync).WithName("JoinWaitlist").WithTags("Scheduling")
            .WithSummary("Join the waitlist of a full class").RequirePermission(Permissions.BookingsOwn)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        gym.MapDelete("/waitlist/{id:guid}", LeaveAsync).WithName("LeaveWaitlist").WithTags("Scheduling")
            .WithSummary("Leave a waitlist").RequirePermission(Permissions.BookingsOwn).ProducesProblem(StatusCodes.Status404NotFound);
        gym.MapPost("/waitlist/{id:guid}/claim", ClaimAsync).WithName("ClaimWaitlistSpot").WithTags("Scheduling")
            .WithSummary("Take a freed spot (first to claim wins)").RequirePermission(Permissions.BookingsOwn)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        gym.MapGet("/me/waitlist", MineAsync).WithName("GetMyWaitlist").WithTags("Scheduling")
            .WithSummary("Where I'm waiting, with my position").RequirePermission(Permissions.BookingsOwn);
    }

    private static async Task<Results<Created<WaitlistResponse>, ProblemHttpResult>> JoinAsync(
        Guid id, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, IBillingApi billing, TimeProvider clock, CancellationToken cancellationToken)
    {
        var me = tenant.GymUserId!.Value;
        var now = clock.GetUtcNow();
        if (await db.ClassSessions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.Status == SessionStatus.Scheduled, cancellationToken) is not { } session)
        {
            return SchedulingErrors.SessionNotFound.ToProblem();
        }

        if (await CheckPersonAsync(db, tenancy, billing, session, me, now, cancellationToken) is { } problem)
        {
            return problem;
        }

        if (session.BookedCount < session.Capacity)
        {
            return SchedulingErrors.SpotsFree.ToProblem();
        }

        var entry = WaitlistEntry.Join(session, me, now);
        db.Waitlist.Add(entry);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return SchedulingErrors.AlreadyWaiting.ToProblem();
        }

        return TypedResults.Created($"/api/v1/gyms/{entry.GymId}/waitlist/{entry.Id}", await ResponseAsync(db, tenancy, entry, session, now, cancellationToken));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> LeaveAsync(Guid id, ITenantContext tenant, SchedulingDbContext db, CancellationToken cancellationToken)
    {
        if (await db.Waitlist.FirstOrDefaultAsync(e => e.Id == id && e.GymUserId == tenant.GymUserId && e.Status == WaitlistStatus.Waiting, cancellationToken) is not { } entry)
        {
            return SchedulingErrors.WaitlistEntryNotFound.ToProblem();
        }

        entry.Leave();
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<WaitlistResponse>, ProblemHttpResult>> ClaimAsync(
        Guid id, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, IBillingApi billing, TimeProvider clock, CancellationToken cancellationToken)
    {
        var me = tenant.GymUserId!.Value;
        var now = clock.GetUtcNow();
        if (await db.Waitlist.FirstOrDefaultAsync(e => e.Id == id && e.GymUserId == me && e.Status == WaitlistStatus.Waiting, cancellationToken) is not { } entry)
        {
            return SchedulingErrors.WaitlistEntryNotFound.ToProblem();
        }

        if (await db.ClassSessions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == entry.ClassSessionId && x.Status == SessionStatus.Scheduled, cancellationToken) is not { } session)
        {
            return SchedulingErrors.SessionNotFound.ToProblem();
        }

        if (await CheckPersonAsync(db, tenancy, billing, session, me, now, cancellationToken) is { } problem)
        {
            return problem;
        }

        var serviceId = await ServiceOfAsync(db, session, cancellationToken);
        var (booking, error, reason) = await BookingEndpoints.TakeSpotAsync(db, billing, session, serviceId, me, now, cancellationToken);
        if (booking is null)
        {
            return reason is null ? error!.ToProblem() : BookingEndpoints.Problem(error!, ("reason", reason)); // someone else was quicker: class_full
        }

        entry.Promote(booking, automatic: false, now);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await ResponseAsync(db, tenancy, entry, session, now, cancellationToken));
    }

    private static async Task<Ok<List<WaitlistResponse>>> MineAsync(ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, TimeProvider clock, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var entries = await db.Waitlist.AsNoTracking().Where(e => e.GymUserId == tenant.GymUserId && e.Status == WaitlistStatus.Waiting).ToListAsync(cancellationToken);
        var list = new List<WaitlistResponse>();
        foreach (var entry in entries)
        {
            var session = await db.ClassSessions.AsNoTracking().SingleAsync(x => x.Id == entry.ClassSessionId, cancellationToken);
            if (session.EndsAt > now)
            {
                list.Add(await ResponseAsync(db, tenancy, entry, session, now, cancellationToken));
            }
        }

        return TypedResults.Ok(list);
    }

    /// <summary>
    /// After a spot was freed (cancellation, more spots): until the promotion cutoff, book the first people waiting one by
    /// one while spots last (someone who can't be booked any more expires and the next one is tried); after it, tell
    /// everyone waiting that the spot is up for grabs.
    /// </summary>
    public static async Task FillFreedSpotsAsync(SchedulingDbContext db, ITenancyApi tenancy, IBillingApi billing, Guid sessionId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var session = await db.ClassSessions.FirstOrDefaultAsync(x => x.Id == sessionId && x.Status == SessionStatus.Scheduled, cancellationToken);
        if (session is null || session.StartsAt <= now)
        {
            return;
        }

        var rules = await tenancy.GetBookingRulesAsync(session.GymId, cancellationToken);
        var waiting = db.Waitlist.Where(e => e.ClassSessionId == sessionId && e.Status == WaitlistStatus.Waiting).OrderBy(e => e.JoinedAt);
        if (now >= session.StartsAt.AddHours(-rules.WaitlistPromotionCutoffHours))
        {
            var people = await waiting.Select(e => e.GymUserId).ToListAsync(cancellationToken);
            if (people.Count > 0)
            {
                session.OfferSpot(people, now);
                await db.SaveChangesAsync(cancellationToken);
            }

            return;
        }

        var serviceId = await ServiceOfAsync(db, session, cancellationToken);
        while (await waiting.FirstOrDefaultAsync(cancellationToken) is { } next)
        {
            if (await BlockedAsync(db, next.GymUserId, now, cancellationToken))
            {
                next.Expire();
                await db.SaveChangesAsync(cancellationToken);
                continue;
            }

            var (booking, error, _) = await BookingEndpoints.TakeSpotAsync(db, billing, session, serviceId, next.GymUserId, now, cancellationToken);
            if (booking is null && error == SchedulingErrors.ClassFull)
            {
                return; // no spot left: the rest keep waiting
            }

            if (booking is null)
            {
                next.Expire(); // no covering plan any more, or already booked another way
            }
            else
            {
                next.Promote(booking, automatic: true, now);
            }

            await db.SaveChangesAsync(cancellationToken);
        }
    }

    /// <summary>The class was cancelled: nobody waits for it any more.</summary>
    public static async Task ExpireAsync(SchedulingDbContext db, Guid sessionId, CancellationToken cancellationToken) =>
        (await db.Waitlist.Where(e => e.ClassSessionId == sessionId && e.Status == WaitlistStatus.Waiting).ToListAsync(cancellationToken)).ForEach(e => e.Expire());

    /// <summary>The same checks as booking: window open, not blocked, not booked already, a plan covers it.</summary>
    private static async Task<ProblemHttpResult?> CheckPersonAsync(
        SchedulingDbContext db, ITenancyApi tenancy, IBillingApi billing, ClassSession session, Guid me, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var rules = await tenancy.GetBookingRulesAsync(session.GymId, cancellationToken);
        if (BookingWindow.CheckBooking(session.StartsAt, now, rules) is { } closed)
        {
            return closed.ToProblem();
        }

        if (await BlockedAsync(db, me, now, cancellationToken))
        {
            return SchedulingErrors.BookingBlocked.ToProblem();
        }

        if (await db.ClassBookings.AnyAsync(b => b.ClassSessionId == session.Id && b.GymUserId == me && b.Status == BookingStatus.Booked, cancellationToken))
        {
            return SchedulingErrors.AlreadyBooked.ToProblem();
        }

        var check = await billing.CanUseAsync(me, await ServiceOfAsync(db, session, cancellationToken), session.LocationId, session.StartsAt, cancellationToken);
        return check.Allowed ? null : BookingEndpoints.Problem(SchedulingErrors.NotCovered, ("reason", check.Denial?.ToString()));
    }

    private static async Task<bool> BlockedAsync(SchedulingDbContext db, Guid gymUserId, DateTimeOffset now, CancellationToken cancellationToken) =>
        (await db.BookingRestrictions.AsNoTracking().Where(r => r.GymUserId == gymUserId && r.LiftedAt == null && r.EndsAt > now).ToListAsync(cancellationToken))
            .Any(r => r.IsActiveAt(now));

    private static Task<Guid> ServiceOfAsync(SchedulingDbContext db, ClassSession session, CancellationToken cancellationToken) =>
        db.ClassTypes.Where(t => t.Id == session.ClassTypeId).Select(t => t.ServiceId).SingleAsync(cancellationToken);

    private static async Task<WaitlistResponse> ResponseAsync(SchedulingDbContext db, ITenancyApi tenancy, WaitlistEntry entry, ClassSession session, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var ahead = await db.Waitlist.CountAsync(e => e.ClassSessionId == entry.ClassSessionId && e.Status == WaitlistStatus.Waiting && e.JoinedAt < entry.JoinedAt, cancellationToken);
        var rules = await tenancy.GetBookingRulesAsync(session.GymId, cancellationToken);
        var free = await db.ClassSessions.Where(x => x.Id == session.Id).Select(x => x.Capacity - x.BookedCount).SingleAsync(cancellationToken);
        var canClaim = entry.Status == WaitlistStatus.Waiting && free > 0 && now >= session.StartsAt.AddHours(-rules.WaitlistPromotionCutoffHours);
        return new WaitlistResponse(entry.Id, entry.ClassSessionId, entry.Status, entry.JoinedAt, ahead + 1, canClaim, entry.BookingId);
    }
}
