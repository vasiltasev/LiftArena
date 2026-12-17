using FluentValidation;
using LiftArena.CheckIn.Contracts;
using LiftArena.Scheduling.Domain;
using LiftArena.Scheduling.Persistence;
using LiftArena.SharedKernel.Auditing;
using LiftArena.SharedKernel.Authorization;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.SharedKernel.Web;
using LiftArena.Tenancy.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Scheduling.Features;

internal sealed record MarkAttendanceRequest(bool Attended);

internal sealed record LiftRestrictionRequest(string Reason);

internal sealed class LiftRestrictionValidator : AbstractValidator<LiftRestrictionRequest>
{
    public LiftRestrictionValidator() =>
        RuleFor(r => r.Reason).Must(r => !string.IsNullOrWhiteSpace(r)).WithErrorCode("common.required").MaximumLength(500).WithErrorCode("common.too_long");
}

/// <param name="Active">Blocking booking right now.</param>
internal sealed record RestrictionResponse(
    Guid Id, string Reason, DateTimeOffset StartsAt, DateTimeOffset EndsAt, bool Active, DateTimeOffset? LiftedAt, Guid? LiftedByGymUserId, string? LiftReason)
{
    public static RestrictionResponse From(BookingRestriction r, DateTimeOffset now) =>
        new(r.Id, r.Reason, r.StartsAt, r.EndsAt, r.IsActiveAt(now), r.LiftedAt, r.LiftedByGymUserId, r.LiftReason);
}

/// <summary>
/// Attendance and no-show blocks (#125). The class's trainer, the desk, Managers and Owners mark who came (a check-in
/// shortly before the class marks it too); a job closes finished classes and turns open bookings into no-shows; too many
/// no-shows block booking for a while; the desk or a manager can lift a block, with the reason kept.
/// </summary>
internal static class Attendance
{
    /// <summary>A check-in this long before the start (until the end) counts as coming to the class.</summary>
    public static readonly TimeSpan CheckInBefore = TimeSpan.FromMinutes(60);

    public static void Map(RouteGroupBuilder gym)
    {
        gym.MapPost("/bookings/{id:guid}/attendance", MarkAsync).WithName("MarkAttendance").WithTags("Scheduling")
            .WithSummary("Mark a booking attended or no-show (the class's trainer, desk, Manager, Owner)").RequirePermission(Permissions.GymRead)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        gym.MapGet("/members/{gymUserId:guid}/restrictions", RestrictionsAsync).WithName("GetMemberRestrictions").WithTags("Scheduling")
            .WithSummary("A member's booking blocks, newest first").RequirePermission(Permissions.BookingsManage);
        gym.MapPost("/restrictions/{id:guid}/lift", LiftAsync).WithName("LiftRestriction").WithTags("Scheduling")
            .WithSummary("Lift a booking block early (reason kept)").WithValidation<LiftRestrictionRequest>().RequirePermission(Permissions.BookingsManage)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    /// <summary>Who may see a class's roster and mark it: the desk / Managers / Owners, or the trainer of that class.</summary>
    public static bool MayManage(ITenantContext tenant, ClassSession session) =>
        tenant.HasPermission(Permissions.BookingsManage) || session.TrainerGymUserId == tenant.GymUserId;

    private static async Task<Results<Ok<BookingResponse>, ProblemHttpResult>> MarkAsync(
        Guid id, MarkAttendanceRequest request, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, TimeProvider clock, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var booking = await db.ClassBookings.FirstOrDefaultAsync(b => b.Id == id, cancellationToken);
        var session = booking is null ? null : await db.ClassSessions.SingleAsync(x => x.Id == booking.ClassSessionId, cancellationToken);
        if (booking is null || session is null || !MayManage(tenant, session))
        {
            return SchedulingErrors.BookingNotFound.ToProblem();
        }

        if (!booking.CanBeMarked || now < session.StartsAt.AddMinutes(-30) || now > session.EndsAt.AddDays(1))
        {
            return SchedulingErrors.AttendanceNotOpen.ToProblem();
        }

        if (request.Attended)
        {
            booking.MarkAttended(now);
        }
        else
        {
            booking.MarkNoShow();
        }

        await db.SaveChangesAsync(cancellationToken);
        if (!request.Attended)
        {
            await BlockIfNeededAsync(db, tenancy, session.GymId, booking.GymUserId, now, cancellationToken);
        }

        return TypedResults.Ok(BookingResponse.From(booking));
    }

    private static async Task<Ok<List<RestrictionResponse>>> RestrictionsAsync(Guid gymUserId, SchedulingDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var list = await db.BookingRestrictions.AsNoTracking().Where(r => r.GymUserId == gymUserId).OrderByDescending(r => r.StartsAt).ToListAsync(cancellationToken);
        return TypedResults.Ok(list.Select(r => RestrictionResponse.From(r, now)).ToList());
    }

    private static async Task<Results<Ok<RestrictionResponse>, ProblemHttpResult>> LiftAsync(
        Guid id, LiftRestrictionRequest request, ITenantContext tenant, SchedulingDbContext db, TimeProvider clock, IAuditLog audit,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (await db.BookingRestrictions.FirstOrDefaultAsync(r => r.Id == id, cancellationToken) is not { } restriction || !restriction.IsActiveAt(now))
        {
            return SchedulingErrors.RestrictionNotFound.ToProblem();
        }

        var endsAt = restriction.EndsAt;
        restriction.Lift(tenant.GymUserId!.Value, request.Reason, now);
        audit.Record(db, new AuditRecord(
            AuditActions.BookingBlockLifted, nameof(BookingRestriction), restriction.Id,
            Before: new { blockedUntil = endsAt }, After: new { blockedUntil = now },
            Reason: request.Reason, SubjectGymUserId: restriction.GymUserId));
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(RestrictionResponse.From(restriction, now));
    }

    /// <summary>Applies the gym's no-show rule to one person (#125): enough recent no-shows and no active block → a new block.</summary>
    public static async Task BlockIfNeededAsync(SchedulingDbContext db, ITenancyApi tenancy, Guid gymId, Guid gymUserId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var restrictions = await db.BookingRestrictions.Where(r => r.GymUserId == gymUserId).ToListAsync(cancellationToken);
        if (restrictions.Any(r => r.IsActiveAt(now)))
        {
            return;
        }

        var rules = await tenancy.GetBookingRulesAsync(gymId, cancellationToken);
        var since = now.AddDays(-rules.NoShowWindowDays);
        var missed = await (
            from b in db.ClassBookings
            join s in db.ClassSessions on b.ClassSessionId equals s.Id
            where b.GymUserId == gymUserId && s.StartsAt >= since
                && (b.Status == BookingStatus.NoShow || (rules.LateCancelCountsAsNoShow && b.Status == BookingStatus.LateCancelled))
            select s.StartsAt).ToListAsync(cancellationToken);
        var lastBlock = restrictions.Where(r => r.Reason == BookingRestriction.NoShowsReason).Select(r => (DateTimeOffset?)r.StartsAt).Max();
        var (count, block) = NoShowRules.Evaluate(missed, now, rules, lastBlock);
        if (block)
        {
            db.BookingRestrictions.Add(BookingRestriction.ForNoShows(gymId, gymUserId, count, now, rules.NoShowBlockDays));
            await db.SaveChangesAsync(cancellationToken);
        }
    }
}

/// <summary>
/// A check-in at the class's location from an hour before the start until the end marks the booking attended (#125,
/// CLAUDE.md Module 4: "member has a class soon at this location → booking marked Attended").
/// </summary>
internal sealed class MarkAttendedOnCheckIn(SchedulingDbContext db) : IDomainEventHandler<CheckedIn>
{
    public async Task HandleAsync(CheckedIn domainEvent, CancellationToken cancellationToken)
    {
        if (!domainEvent.IsGymEntry)
        {
            return; // a sauna door scan says nothing about coming to a class
        }

        var at = domainEvent.OccurredAt;
        var latest = at + Attendance.CheckInBefore;
        var bookings = await (
            from b in db.ClassBookings
            join s in db.ClassSessions on b.ClassSessionId equals s.Id
            where b.GymUserId == domainEvent.GymUserId && b.Status == BookingStatus.Booked && s.LocationId == domainEvent.LocationId
                && s.Status == SessionStatus.Scheduled && s.StartsAt <= latest && s.EndsAt >= at
            select b).ToListAsync(cancellationToken);
        bookings.ForEach(b => b.MarkAttended(at));
        await db.SaveChangesAsync(cancellationToken);
    }
}
