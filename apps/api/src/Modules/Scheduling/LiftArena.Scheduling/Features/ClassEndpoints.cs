using FluentValidation;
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

/// <param name="Version">Send back as If-Match when saving (also in the ETag header).</param>
internal sealed record ClassScheduleResponse(
    Guid Id, Guid ClassTypeId, Guid LocationId, Guid SpaceId, Guid TrainerGymUserId, IReadOnlyList<DayOfWeek> DaysOfWeek, string StartTimeLocal,
    int DurationMinutes, int Capacity, int? MinParticipants, DateOnly ValidFrom, DateOnly? ValidUntil, bool IsActive, uint Version)
{
    public static ClassScheduleResponse From(ClassSchedule s) => new(
        s.Id, s.ClassTypeId, s.LocationId, s.SpaceId, s.TrainerGymUserId, s.Days, AvailabilityDto.Format(s.StartTimeLocal), s.DurationMinutes,
        s.Capacity, s.MinParticipants, s.ValidFrom, s.ValidUntil, s.IsActive, s.Version);
}

/// <param name="StartTimeLocal">"HH:mm" in the location's time zone.</param>
/// <param name="Capacity">At most the space's capacity.</param>
internal sealed record ClassScheduleRequest(
    Guid ClassTypeId, Guid SpaceId, Guid TrainerGymUserId, IReadOnlyList<DayOfWeek> DaysOfWeek, string StartTimeLocal, int DurationMinutes,
    int Capacity, DateOnly ValidFrom, int? MinParticipants = null, DateOnly? ValidUntil = null)
{
    public ClassScheduleSettings ToSettings()
    {
        AvailabilityDto.TryParse(StartTimeLocal, out var start);
        return new(ClassTypeId, SpaceId, TrainerGymUserId, DaysOfWeek, start, DurationMinutes, Capacity, MinParticipants, ValidFrom, ValidUntil);
    }
}

internal sealed class ClassScheduleRequestValidator : AbstractValidator<ClassScheduleRequest>
{
    public ClassScheduleRequestValidator()
    {
        RuleFor(r => r.DaysOfWeek).NotEmpty().WithErrorCode(SchedulingErrors.DaysInvalid)
            .Must(d => d is null || d.All(Enum.IsDefined)).WithErrorCode(SchedulingErrors.DaysInvalid);
        RuleFor(r => r.StartTimeLocal).Must(t => AvailabilityDto.TryParse(t, out _)).WithErrorCode(SchedulingErrors.AvailabilityTimeInvalid);
        RuleFor(r => r.DurationMinutes).InclusiveBetween(5, 480).WithErrorCode(SchedulingErrors.DurationInvalid);
        RuleFor(r => r.Capacity).InclusiveBetween(1, 1000).WithErrorCode(SchedulingErrors.CapacityInvalid);
        RuleFor(r => r.MinParticipants).Must((r, min) => min is null || (min >= 1 && min <= r.Capacity)).WithErrorCode(SchedulingErrors.MinParticipantsInvalid);
        RuleFor(r => r.ValidUntil).Must((r, until) => until is null || until >= r.ValidFrom).WithErrorCode(SchedulingErrors.AvailabilityDatesInvalid);
    }
}

internal sealed record ClassSessionResponse(
    Guid Id, Guid ClassTypeId, Guid LocationId, Guid SpaceId, Guid? ScheduleId, Guid TrainerGymUserId, DateTimeOffset StartsAt, DateTimeOffset EndsAt,
    int Capacity, int BookedCount, int? MinParticipants, SessionStatus Status, string? CancellationReason, bool IsEdited, bool RunAnyway,
    DateTimeOffset? MinCheckedAt)
{
    public static ClassSessionResponse From(ClassSession s) => new(
        s.Id, s.ClassTypeId, s.LocationId, s.SpaceId, s.ScheduleId, s.TrainerGymUserId, s.StartsAt, s.EndsAt, s.Capacity, s.BookedCount,
        s.MinParticipants, s.Status, s.CancellationReason, s.IsEdited, s.RunAnyway, s.MinCheckedAt);
}

internal sealed record OneOffSessionRequest(
    Guid ClassTypeId, Guid SpaceId, Guid TrainerGymUserId, DateTimeOffset StartsAt, int DurationMinutes, int Capacity, int? MinParticipants = null);

internal sealed class OneOffSessionValidator : AbstractValidator<OneOffSessionRequest>
{
    public OneOffSessionValidator()
    {
        RuleFor(r => r.DurationMinutes).InclusiveBetween(5, 480).WithErrorCode(SchedulingErrors.DurationInvalid);
        RuleFor(r => r.Capacity).InclusiveBetween(1, 1000).WithErrorCode(SchedulingErrors.CapacityInvalid);
        RuleFor(r => r.MinParticipants).Must((r, min) => min is null || (min >= 1 && min <= r.Capacity)).WithErrorCode(SchedulingErrors.MinParticipantsInvalid);
    }
}

/// <summary>One session only: a substitute trainer or a different number of spots.</summary>
internal sealed record EditSessionRequest(Guid TrainerGymUserId, int Capacity, int? MinParticipants = null);

internal sealed class EditSessionValidator : AbstractValidator<EditSessionRequest>
{
    public EditSessionValidator()
    {
        RuleFor(r => r.Capacity).InclusiveBetween(1, 1000).WithErrorCode(SchedulingErrors.CapacityInvalid);
        RuleFor(r => r.MinParticipants).Must((r, min) => min is null || (min >= 1 && min <= r.Capacity)).WithErrorCode(SchedulingErrors.MinParticipantsInvalid);
    }
}

internal sealed record CancelSessionRequest(string? Reason);

internal sealed class CancelSessionValidator : AbstractValidator<CancelSessionRequest>
{
    public CancelSessionValidator() => RuleFor(r => r.Reason).MaximumLength(500).WithErrorCode("common.too_long");
}

/// <summary>
/// Class schedules and sessions (#122, flow 5). Everyone at the gym reads them; Owners and Managers change them, Managers
/// only at their own locations. Saving a schedule creates its sessions for the next 4 weeks straight away (all or none:
/// a clash in the space is refused with 409); the daily job keeps extending them.
/// </summary>
internal static class ClassEndpoints
{
    private const int MaxRangeDays = 42;

    public static void Map(RouteGroupBuilder gym)
    {
        var schedules = gym.MapGroup("/class-schedules").WithTags("Scheduling");
        schedules.MapGet("/", ListSchedulesAsync).WithName("GetClassSchedules").WithSummary("Repeating classes (ended ones with ?includeEnded=true)")
            .RequirePermission(Permissions.ScheduleRead);
        schedules.MapGet("/{id:guid}", GetScheduleAsync).WithName("GetClassSchedule").WithSummary("One repeating class, with its ETag")
            .RequirePermission(Permissions.ScheduleRead).ProducesProblem(StatusCodes.Status404NotFound);
        schedules.MapPost("/", CreateScheduleAsync).WithName("CreateClassSchedule").WithSummary("Add a repeating class (sessions for the next 4 weeks are created)")
            .WithValidation<ClassScheduleRequest>().RequirePermission(Permissions.ScheduleManage)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        schedules.MapPut("/{id:guid}", UpdateScheduleAsync).WithName("UpdateClassSchedule")
            .WithSummary("Change a repeating class (If-Match); future sessions not edited by hand follow").WithValidation<ClassScheduleRequest>()
            .RequirePermission(Permissions.ScheduleManage).ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        schedules.MapDelete("/{id:guid}", EndScheduleAsync).WithName("EndClassSchedule")
            .WithSummary("End a repeating class: its future sessions are removed, past ones kept").RequirePermission(Permissions.ScheduleManage)
            .ProducesProblem(StatusCodes.Status404NotFound);

        var sessions = gym.MapGroup("/class-sessions").WithTags("Scheduling");
        sessions.MapGet("/", ListSessionsAsync).WithName("GetClassSessions").WithSummary("Sessions between two instants (at most 42 days)")
            .RequirePermission(Permissions.ScheduleRead);
        sessions.MapGet("/{id:guid}", GetSessionAsync).WithName("GetClassSession").WithSummary("One session")
            .RequirePermission(Permissions.ScheduleRead).ProducesProblem(StatusCodes.Status404NotFound);
        sessions.MapPost("/", CreateOneOffAsync).WithName("CreateClassSession").WithSummary("Add a one-off session")
            .WithValidation<OneOffSessionRequest>().RequirePermission(Permissions.ScheduleManage).ProducesProblem(StatusCodes.Status409Conflict);
        sessions.MapPut("/{id:guid}", EditSessionAsync).WithName("EditClassSession").WithSummary("Change one session: trainer, spots")
            .WithValidation<EditSessionRequest>().RequirePermission(Permissions.ScheduleManage).ProducesProblem(StatusCodes.Status404NotFound);
        sessions.MapPost("/{id:guid}/run-anyway", RunAnywayAsync).WithName("RunClassAnyway")
            .WithSummary("Keep a class even if fewer than the minimum book it (its trainer, Manager, Owner)").RequirePermission(Permissions.GymRead)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        sessions.MapPost("/{id:guid}/cancel", CancelSessionAsync).WithName("CancelClassSession").WithSummary("Cancel one session")
            .WithValidation<CancelSessionRequest>().RequirePermission(Permissions.ScheduleManage)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
    }

    // ---------- schedules ----------

    private static async Task<Ok<List<ClassScheduleResponse>>> ListSchedulesAsync(
        SchedulingDbContext db, CancellationToken cancellationToken, Guid? locationId = null, bool includeEnded = false)
    {
        var list = await db.ClassSchedules.AsNoTracking()
            .Where(s => (includeEnded || s.IsActive) && (locationId == null || s.LocationId == locationId))
            .OrderBy(s => s.StartTimeLocal).ToListAsync(cancellationToken);
        return TypedResults.Ok(list.Select(ClassScheduleResponse.From).ToList());
    }

    private static async Task<Results<Ok<ClassScheduleResponse>, ProblemHttpResult>> GetScheduleAsync(
        Guid id, HttpResponse response, SchedulingDbContext db, CancellationToken cancellationToken)
    {
        if (await db.ClassSchedules.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, cancellationToken) is not { } schedule)
        {
            return SchedulingErrors.ScheduleNotFound.ToProblem();
        }

        ETags.Set(response, schedule.Version);
        return TypedResults.Ok(ClassScheduleResponse.From(schedule));
    }

    private static async Task<Results<Created<ClassScheduleResponse>, ProblemHttpResult>> CreateScheduleAsync(
        ClassScheduleRequest request, HttpResponse response, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var gymId = tenant.GymId!.Value;
        var checkedRefs = await CheckAsync(db, tenancy, tenant, request.ClassTypeId, request.SpaceId, request.TrainerGymUserId, request.Capacity, cancellationToken);
        if (checkedRefs.Problem is { } problem)
        {
            return problem;
        }

        var schedule = ClassSchedule.Create(gymId, checkedRefs.Space!.LocationId, request.ToSettings());
        db.ClassSchedules.Add(schedule);
        if (await SessionGeneration.FillAllOrNothingAsync(db, schedule, checkedRefs.Zone!, clock.GetUtcNow(), cancellationToken) is { } clash)
        {
            return SpaceTaken(clash);
        }

        if (await TrySaveAsync(db, cancellationToken) is { } saveProblem)
        {
            return saveProblem;
        }

        ETags.Set(response, schedule.Version);
        return TypedResults.Created($"/api/v1/gyms/{gymId}/class-schedules/{schedule.Id}", ClassScheduleResponse.From(schedule));
    }

    private static async Task<Results<Ok<ClassScheduleResponse>, ProblemHttpResult>> UpdateScheduleAsync(
        Guid id, ClassScheduleRequest request, HttpRequest http, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        if (!ETags.TryReadIfMatch(http, out var expected))
        {
            return ETags.Missing.ToProblem();
        }

        if (await db.ClassSchedules.FirstOrDefaultAsync(s => s.Id == id && s.IsActive, cancellationToken) is not { } schedule)
        {
            return SchedulingErrors.ScheduleNotFound.ToProblem();
        }

        if (!tenant.CanActAt(schedule.LocationId))
        {
            return AccessErrors.Forbidden.ToProblem();
        }

        if (schedule.Version != expected)
        {
            return ETags.Stale.ToProblem();
        }

        var checkedRefs = await CheckAsync(db, tenancy, tenant, request.ClassTypeId, request.SpaceId, request.TrainerGymUserId, request.Capacity, cancellationToken);
        if (checkedRefs.Problem is { } problem)
        {
            return problem;
        }

        if (checkedRefs.Space!.LocationId != schedule.LocationId)
        {
            return ValidationProblems.Field("spaceId", SchedulingErrors.SpaceInvalid); // a schedule stays at its location
        }

        // Future sessions nobody changed by hand (and nobody booked yet) follow the template: replaced, then re-created.
        var now = clock.GetUtcNow();
        db.ClassSessions.RemoveRange(await db.ClassSessions
            .Where(x => x.ScheduleId == id && x.StartsAt > now && x.Status == SessionStatus.Scheduled && !x.IsEdited && x.BookedCount == 0)
            .ToListAsync(cancellationToken));
        await db.SaveChangesAsync(cancellationToken); // the old ones must be gone before the clash check sees the space
        schedule.Change(request.ToSettings());
        db.Entry(schedule).Property(s => s.Version).OriginalValue = expected;
        if (await SessionGeneration.FillAllOrNothingAsync(db, schedule, checkedRefs.Zone!, now, cancellationToken) is { } clash)
        {
            return SpaceTaken(clash);
        }

        if (await TrySaveAsync(db, cancellationToken) is { } saveProblem)
        {
            return saveProblem;
        }

        ETags.Set(http.HttpContext.Response, schedule.Version);
        return TypedResults.Ok(ClassScheduleResponse.From(schedule));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> EndScheduleAsync(
        Guid id, ITenantContext tenant, SchedulingDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (await db.ClassSchedules.FirstOrDefaultAsync(s => s.Id == id && s.IsActive, cancellationToken) is not { } schedule)
        {
            return SchedulingErrors.ScheduleNotFound.ToProblem();
        }

        if (!tenant.CanActAt(schedule.LocationId))
        {
            return AccessErrors.Forbidden.ToProblem();
        }

        var now = clock.GetUtcNow();
        schedule.End();
        db.ClassSessions.RemoveRange(await db.ClassSessions
            .Where(x => x.ScheduleId == id && x.StartsAt > now && x.Status == SessionStatus.Scheduled && x.BookedCount == 0)
            .ToListAsync(cancellationToken));
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    // ---------- sessions ----------

    private static async Task<Results<Ok<List<ClassSessionResponse>>, ProblemHttpResult>> ListSessionsAsync(
        DateTimeOffset from, DateTimeOffset to, SchedulingDbContext db, CancellationToken cancellationToken,
        Guid? locationId = null, Guid? spaceId = null, Guid? classTypeId = null, Guid? trainerGymUserId = null)
    {
        if (to <= from || to - from > TimeSpan.FromDays(MaxRangeDays))
        {
            return ValidationProblems.Field("to", SchedulingErrors.RangeInvalid);
        }

        var list = await db.ClassSessions.AsNoTracking()
            .Where(x => x.StartsAt < to && x.EndsAt > from
                && (locationId == null || x.LocationId == locationId)
                && (spaceId == null || x.SpaceId == spaceId)
                && (classTypeId == null || x.ClassTypeId == classTypeId)
                && (trainerGymUserId == null || x.TrainerGymUserId == trainerGymUserId))
            .OrderBy(x => x.StartsAt).ToListAsync(cancellationToken);
        return TypedResults.Ok(list.Select(ClassSessionResponse.From).ToList());
    }

    private static async Task<Results<Ok<ClassSessionResponse>, ProblemHttpResult>> GetSessionAsync(Guid id, SchedulingDbContext db, CancellationToken cancellationToken) =>
        await db.ClassSessions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken) is { } session
            ? TypedResults.Ok(ClassSessionResponse.From(session))
            : SchedulingErrors.SessionNotFound.ToProblem();

    private static async Task<Results<Created<ClassSessionResponse>, ProblemHttpResult>> CreateOneOffAsync(
        OneOffSessionRequest request, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (request.StartsAt <= clock.GetUtcNow())
        {
            return ValidationProblems.Field("startsAt", SchedulingErrors.SessionInPast);
        }

        var checkedRefs = await CheckAsync(db, tenancy, tenant, request.ClassTypeId, request.SpaceId, request.TrainerGymUserId, request.Capacity, cancellationToken);
        if (checkedRefs.Problem is { } problem)
        {
            return problem;
        }

        var space = checkedRefs.Space!;
        var session = ClassSession.OneOff(
            tenant.GymId!.Value, space.LocationId, request.ClassTypeId, space.Id, request.TrainerGymUserId, request.StartsAt.ToUniversalTime(),
            request.DurationMinutes, request.Capacity, request.MinParticipants);
        db.ClassSessions.Add(session);
        if (await TrySaveAsync(db, cancellationToken) is { } saveProblem)
        {
            return saveProblem;
        }

        return TypedResults.Created($"/api/v1/gyms/{session.GymId}/class-sessions/{session.Id}", ClassSessionResponse.From(session));
    }

    private static async Task<Results<Ok<ClassSessionResponse>, ProblemHttpResult>> EditSessionAsync(
        Guid id, EditSessionRequest request, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, IBillingApi billing, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        if (await db.ClassSessions.FirstOrDefaultAsync(x => x.Id == id, cancellationToken) is not { } session)
        {
            return SchedulingErrors.SessionNotFound.ToProblem();
        }

        if (!tenant.CanActAt(session.LocationId))
        {
            return AccessErrors.Forbidden.ToProblem();
        }

        if (session.Status != SessionStatus.Scheduled || session.EndsAt <= clock.GetUtcNow())
        {
            return SchedulingErrors.SessionClosed.ToProblem();
        }

        var checkedRefs = await CheckAsync(db, tenancy, tenant, session.ClassTypeId, session.SpaceId, request.TrainerGymUserId, request.Capacity, cancellationToken);
        if (checkedRefs.Problem is { } problem)
        {
            return problem;
        }

        if (request.Capacity < session.BookedCount)
        {
            return ValidationProblems.Field("capacity", SchedulingErrors.CapacityBelowBooked);
        }

        var more = request.Capacity > session.Capacity;
        session.Edit(request.TrainerGymUserId, request.Capacity, request.MinParticipants);
        await db.SaveChangesAsync(cancellationToken);
        if (more)
        {
            await Waitlist.FillFreedSpotsAsync(db, tenancy, billing, id, clock.GetUtcNow(), cancellationToken); // new spots go to the waitlist first
            await db.Entry(session).ReloadAsync(cancellationToken);
        }

        return TypedResults.Ok(ClassSessionResponse.From(session));
    }

    private static async Task<Results<Ok<ClassSessionResponse>, ProblemHttpResult>> CancelSessionAsync(
        Guid id, CancelSessionRequest request, ITenantContext tenant, SchedulingDbContext db, IBillingApi billing, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        if (await db.ClassSessions.FirstOrDefaultAsync(x => x.Id == id, cancellationToken) is not { } session)
        {
            return SchedulingErrors.SessionNotFound.ToProblem();
        }

        if (!tenant.CanActAt(session.LocationId))
        {
            return AccessErrors.Forbidden.ToProblem();
        }

        var now = clock.GetUtcNow();
        if (session.Status != SessionStatus.Scheduled || session.EndsAt <= now)
        {
            return SchedulingErrors.SessionClosed.ToProblem();
        }

        await CancelWithBookingsAsync(db, billing, session, request.Reason, now, cancellationToken);
        return TypedResults.Ok(ClassSessionResponse.From(session));
    }

    /// <summary>
    /// The gym cancels a class (by hand, or the minimum group size check, #49): everyone booked is cancelled for free and
    /// gets the class back, the waitlist is cleared, and the event tells them (urgent notice in Phase 3).
    /// </summary>
    public static async Task CancelWithBookingsAsync(
        SchedulingDbContext db, IBillingApi billing, ClassSession session, string? reason, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var bookings = await db.ClassBookings.Where(b => b.ClassSessionId == session.Id && b.Status == BookingStatus.Booked).ToListAsync(cancellationToken);
        bookings.ForEach(b => b.CancelByGym(now));
        session.Cancel(reason, now, [.. bookings.Select(b => b.GymUserId)]);
        await Waitlist.ExpireAsync(db, session.Id, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await BookingEndpoints.RefundAsync(db, billing, session, bookings, now, cancellationToken);
    }

    private static async Task<Results<Ok<ClassSessionResponse>, ProblemHttpResult>> RunAnywayAsync(
        Guid id, ITenantContext tenant, SchedulingDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (await db.ClassSessions.FirstOrDefaultAsync(x => x.Id == id, cancellationToken) is not { } session
            || !(session.TrainerGymUserId == tenant.GymUserId || (tenant.HasPermission(Permissions.ScheduleManage) && tenant.CanActAt(session.LocationId))))
        {
            return SchedulingErrors.SessionNotFound.ToProblem();
        }

        if (session.Status != SessionStatus.Scheduled || session.StartsAt <= clock.GetUtcNow())
        {
            return SchedulingErrors.SessionClosed.ToProblem();
        }

        session.KeepEvenBelowMinimum();
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(ClassSessionResponse.From(session));
    }

    // ---------- shared ----------

    private sealed record Refs(Space? Space, TimeZoneInfo? Zone, ProblemHttpResult? Problem);

    /// <summary>The class type, space and trainer must be active here; the spots must fit the space; Managers only at their own locations.</summary>
    private static async Task<Refs> CheckAsync(
        SchedulingDbContext db, ITenancyApi tenancy, ITenantContext tenant, Guid classTypeId, Guid spaceId, Guid trainer, int capacity, CancellationToken cancellationToken)
    {
        var gymId = tenant.GymId!.Value;
        if (!await db.ClassTypes.AnyAsync(t => t.Id == classTypeId && t.IsActive, cancellationToken))
        {
            return new(null, null, ValidationProblems.Field("classTypeId", SchedulingErrors.ClassTypeInvalid));
        }

        var space = await db.Spaces.AsNoTracking().FirstOrDefaultAsync(s => s.Id == spaceId && s.IsActive, cancellationToken);
        if (space is null || !(await tenancy.GetActiveLocationIdsAsync(gymId, cancellationToken)).Contains(space.LocationId))
        {
            return new(null, null, ValidationProblems.Field("spaceId", SchedulingErrors.SpaceInvalid));
        }

        if (!tenant.CanActAt(space.LocationId))
        {
            return new(null, null, AccessErrors.Forbidden.ToProblem());
        }

        if (capacity > space.Capacity)
        {
            return new(null, null, ValidationProblems.Field("capacity", SchedulingErrors.CapacityOverSpace));
        }

        var person = await tenancy.GetGymUserAsync(gymId, trainer, cancellationToken);
        if (person is not { Status: "Active" } || !person.Roles.Contains("Trainer"))
        {
            return new(null, null, ValidationProblems.Field("trainerGymUserId", SchedulingErrors.TrainerInvalid));
        }

        var zoneId = await tenancy.GetLocationTimeZoneAsync(gymId, space.LocationId, cancellationToken);
        return new(space, TimeZoneInfo.FindSystemTimeZoneById(zoneId ?? "Europe/Skopje"), null);
    }

    private static ProblemHttpResult SpaceTaken(DateTimeOffset at) =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: SchedulingErrors.SpaceTaken.Message,
            extensions: new Dictionary<string, object?> { ["code"] = SchedulingErrors.SpaceTaken.Code, ["at"] = at });

    /// <summary>The exclusion constraint is the last word: a session that slipped past the check is still refused.</summary>
    private static async Task<ProblemHttpResult?> TrySaveAsync(SchedulingDbContext db, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: SessionGeneration.SpaceTakenState })
        {
            return SchedulingErrors.SpaceTaken.ToProblem();
        }
        catch (DbUpdateConcurrencyException)
        {
            return ETags.Stale.ToProblem();
        }
    }
}
