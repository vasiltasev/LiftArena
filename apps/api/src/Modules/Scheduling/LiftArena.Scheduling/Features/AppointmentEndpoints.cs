using FluentValidation;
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

internal sealed record SlotResponse(Guid LocationId, DateTimeOffset StartsAt, DateTimeOffset EndsAt);

internal sealed record BookAppointmentRequest(Guid ServiceId, Guid ProviderGymUserId, DateTimeOffset StartsAt, string? Notes = null);

internal sealed class BookAppointmentValidator : AbstractValidator<BookAppointmentRequest>
{
    public BookAppointmentValidator() => RuleFor(r => r.Notes).MaximumLength(500).WithErrorCode("common.too_long");
}

internal sealed record AppointmentReasonRequest(string? Reason = null);

internal sealed class AppointmentReasonValidator : AbstractValidator<AppointmentReasonRequest>
{
    public AppointmentReasonValidator() => RuleFor(r => r.Reason).MaximumLength(500).WithErrorCode("common.too_long");
}

internal sealed record FinishAppointmentRequest(bool Attended);

/// <param name="ServiceName">The service as the gym named it ("Personal training").</param>
/// <param name="OtherFirstName">The provider for a member, the member for a provider or the desk.</param>
internal sealed record AppointmentResponse(
    Guid Id, Guid ServiceId, string ServiceName, Guid LocationId, Guid ProviderGymUserId, Guid MemberGymUserId, string OtherFirstName,
    string OtherLastName, DateTimeOffset StartsAt, DateTimeOffset EndsAt, AppointmentStatus Status, string? Notes, DateTimeOffset? RespondBy,
    string? CancellationReason, DateTimeOffset CancelsFreeUntil, Guid? SeriesId = null);

/// <summary>
/// Appointments (#126, flow 6). Members see free slots of a provider (calculated, never stored), book one (instant or
/// as a request when the service needs approval), and Billing counts the use with the appointment as reference, all in
/// one transaction under a per-provider lock: the database refuses overlapping appointments (exclusion constraint) and
/// the lock makes the "not while teaching a class" check safe. Declined, expired and timely cancelled appointments give
/// the use back.
/// </summary>
internal static class AppointmentEndpoints
{
    public const string UsageReference = "Appointment";

    public static void Map(RouteGroupBuilder gym)
    {
        gym.MapGet("/providers/{gymUserId:guid}/slots", SlotsAsync).WithName("GetProviderSlots").WithTags("Scheduling")
            .WithSummary("A provider's free slots for a service, dates in the location's time (max 31 days)").RequirePermission(Permissions.ScheduleRead)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesValidationProblem();

        gym.MapPost("/appointments", BookAsync).WithName("BookAppointment").WithTags("Scheduling")
            .WithSummary("Book (or request) an appointment for yourself (Idempotency-Key required)").RequirePermission(Permissions.BookingsOwn)
            .WithValidation<BookAppointmentRequest>().WithIdempotency<SchedulingDbContext>()
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        gym.MapGet("/me/appointments", MineAsync).WithName("GetMyAppointments").WithTags("Scheduling")
            .WithSummary("My appointments as a member, from a day ago on").RequirePermission(Permissions.BookingsOwn);

        gym.MapGet("/appointments", ListAsync).WithName("GetAppointments").WithTags("Scheduling")
            .WithSummary("A provider's appointments in a range (the provider themselves, desk, Manager, Owner)").RequirePermission(Permissions.GymRead)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        gym.MapPost("/appointments/{id:guid}/approve", ApproveAsync).WithName("ApproveAppointment").WithTags("Scheduling")
            .WithSummary("Approve a request (the provider)").RequirePermission(Permissions.GymRead)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        gym.MapPost("/appointments/{id:guid}/decline", DeclineAsync).WithName("DeclineAppointment").WithTags("Scheduling")
            .WithSummary("Decline a request (the provider); the use goes back").RequirePermission(Permissions.GymRead)
            .WithValidation<AppointmentReasonRequest>()
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        gym.MapPost("/appointments/{id:guid}/cancel", CancelAsync).WithName("CancelAppointment").WithTags("Scheduling")
            .WithSummary("Cancel (the member, the provider, Manager, Owner)").RequirePermission(Permissions.BookingsOwn)
            .WithValidation<AppointmentReasonRequest>()
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        gym.MapPost("/appointments/{id:guid}/finish", FinishAsync).WithName("FinishAppointment").WithTags("Scheduling")
            .WithSummary("Mark a started appointment as held or missed (the provider, Manager, Owner)").RequirePermission(Permissions.GymRead)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<Results<Ok<List<SlotResponse>>, ProblemHttpResult>> SlotsAsync(
        Guid gymUserId, Guid serviceId, DateOnly from, DateOnly to, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy,
        IBillingApi billing, TimeProvider clock, CancellationToken cancellationToken, bool series = false)
    {
        if (to < from || to.DayNumber - from.DayNumber > 30)
        {
            return ValidationProblems.Field("to", SchedulingErrors.SlotRangeInvalid);
        }

        if (await ProviderAsync(db, tenancy, billing, tenant.GymId!.Value, gymUserId, serviceId, cancellationToken) is not { } service)
        {
            return SchedulingErrors.ProviderNotFound.ToProblem();
        }

        // series: another time for one week of a weekly series (#204), which may lie past the normal booking window.
        var slots = await FreeSlotsAsync(
            db, tenancy, tenant.GymId!.Value, gymUserId, service.DurationMinutes ?? 60, from, to, clock.GetUtcNow(), cancellationToken,
            series ? AppointmentSeriesEndpoints.SeriesDaysAhead : null);
        return TypedResults.Ok(slots.Select(s => new SlotResponse(s.LocationId, s.StartsAt, s.EndsAt)).ToList());
    }

    private static async Task<Results<Created<AppointmentResponse>, ProblemHttpResult>> BookAsync(
        BookAppointmentRequest request, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, IBillingApi billing, IIdentityApi identity,
        TimeProvider clock, CancellationToken cancellationToken)
    {
        var gymId = tenant.GymId!.Value;
        var me = tenant.GymUserId!.Value;
        if (await ProviderAsync(db, tenancy, billing, gymId, request.ProviderGymUserId, request.ServiceId, cancellationToken) is not { } service)
        {
            return SchedulingErrors.ProviderNotFound.ToProblem();
        }

        if (request.ProviderGymUserId == me)
        {
            return SchedulingErrors.OwnAppointment.ToProblem();
        }

        var rules = await tenancy.GetBookingRulesAsync(gymId, cancellationToken);
        var (appointment, problem) = await TryBookAsync(
            db, tenancy, billing, gymId, me, request.ProviderGymUserId, service, request.StartsAt, request.Notes, null, rules, clock.GetUtcNow(), cancellationToken);
        if (appointment is null)
        {
            return problem!;
        }

        var response = (await ToResponsesAsync([appointment], forMember: true, tenant, tenancy, billing, identity, rules, cancellationToken))[0];
        return TypedResults.Created($"/api/v1/gyms/{gymId}/appointments/{appointment.Id}", response);
    }

    /// <summary>
    /// Books one appointment (#126), also used for every date of a series (#188): the time must be one of the provider's
    /// free slots, the member's plan must cover it, and the insert + the counted use commit together under a per-provider
    /// lock (the database's exclusion constraint refuses overlaps). Returns the appointment, or the problem to answer.
    /// </summary>
    public static async Task<(Appointment? Appointment, ProblemHttpResult? Problem)> TryBookAsync(
        SchedulingDbContext db, ITenancyApi tenancy, IBillingApi billing, Guid gymId, Guid member, Guid provider, ServiceInfo service, DateTimeOffset startsAt,
        string? notes, Guid? seriesId, BookingRules rules, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // The requested time must be one of the slots offered: the same rules as the list the member chose from. The
        // window is a day either side, so a slot that's a different local date than in UTC is still found.
        var minutes = service.DurationMinutes ?? 60;
        var day = DateOnly.FromDateTime(startsAt.UtcDateTime);
        var slot = (await FreeSlotsAsync(
                db, tenancy, gymId, provider, minutes, day.AddDays(-1), day.AddDays(1), now, cancellationToken,
                seriesId is null ? null : AppointmentSeriesEndpoints.SeriesDaysAhead))
            .FirstOrDefault(s => s.StartsAt == startsAt.ToUniversalTime());
        if (slot is null)
        {
            return (null, SchedulingErrors.SlotUnavailable.ToProblem());
        }

        var check = await billing.CanUseAsync(member, service.Id, slot.LocationId, slot.StartsAt, cancellationToken);
        if (!check.Allowed)
        {
            return (null, BookingEndpoints.Problem(SchedulingErrors.NotCovered, ("reason", check.Denial?.ToString())));
        }

        var appointment = Appointment.Create(
            gymId, slot.LocationId, service.Id, provider, member, slot.StartsAt, minutes, service.RequiresApproval, notes, now,
            rules.AppointmentApprovalTimeoutHours);
        if (seriesId is { } series)
        {
            appointment.InSeries(series);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // One booking per provider at a time from here to the commit: classes they teach are checked in code, and
        // without the lock a class and an appointment saved at the same moment could both pass that check.
        await LockProviderAsync(db, provider, cancellationToken);
        if (await TeachesAsync(db, provider, slot.StartsAt, slot.EndsAt, cancellationToken))
        {
            return (null, SchedulingErrors.SlotUnavailable.ToProblem());
        }

        db.Appointments.Add(appointment);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.ExclusionViolation })
        {
            db.Entry(appointment).State = EntityState.Detached;
            return (null, SchedulingErrors.SlotUnavailable.ToProblem()); // someone else took it a moment ago
        }

        var decision = await billing.RecordUsageAsync(member, service.Id, slot.LocationId, slot.StartsAt, UsageReference, appointment.Id, cancellationToken);
        if (!decision.Allowed)
        {
            db.Entry(appointment).State = EntityState.Detached;
            return (null, BookingEndpoints.Problem(SchedulingErrors.NotCovered, ("reason", decision.Denial?.ToString())));
        }

        appointment.PaidBy(decision.MemberPlanId!.Value);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            await billing.RefundUsageAsync(decision.MemberPlanId!.Value, service.Id, UsageReference, appointment.Id, now, CancellationToken.None);
            throw;
        }

        return (appointment, null);
    }

    private static async Task<Ok<List<AppointmentResponse>>> MineAsync(
        ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, IBillingApi billing, IIdentityApi identity, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var me = tenant.GymUserId!.Value;
        var since = clock.GetUtcNow().AddDays(-1);
        var rows = await db.Appointments.AsNoTracking().Where(a => a.MemberGymUserId == me && a.EndsAt > since).OrderBy(a => a.StartsAt).ToListAsync(cancellationToken);
        var rules = await tenancy.GetBookingRulesAsync(tenant.GymId!.Value, cancellationToken);
        return TypedResults.Ok(await ToResponsesAsync(rows, forMember: true, tenant, tenancy, billing, identity, rules, cancellationToken));
    }

    private static async Task<Results<Ok<List<AppointmentResponse>>, ProblemHttpResult>> ListAsync(
        Guid providerGymUserId, DateTimeOffset from, DateTimeOffset to, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy,
        IBillingApi billing, IIdentityApi identity, CancellationToken cancellationToken)
    {
        if (providerGymUserId != tenant.GymUserId && !tenant.HasPermission(Permissions.BookingsManage))
        {
            return AccessErrors.Forbidden.ToProblem();
        }

        var rows = await db.Appointments.AsNoTracking()
            .Where(a => a.ProviderGymUserId == providerGymUserId && a.EndsAt > from && a.StartsAt < to)
            .OrderBy(a => a.StartsAt).Take(500).ToListAsync(cancellationToken);
        var rules = await tenancy.GetBookingRulesAsync(tenant.GymId!.Value, cancellationToken);
        return TypedResults.Ok(await ToResponsesAsync(rows, forMember: false, tenant, tenancy, billing, identity, rules, cancellationToken));
    }

    private static async Task<Results<Ok<AppointmentResponse>, ProblemHttpResult>> ApproveAsync(
        Guid id, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, IBillingApi billing, IIdentityApi identity, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (await db.Appointments.FirstOrDefaultAsync(a => a.Id == id && a.ProviderGymUserId == tenant.GymUserId, cancellationToken) is not { } appointment)
        {
            return SchedulingErrors.AppointmentNotFound.ToProblem();
        }

        if (!appointment.CanBeAnswered(now))
        {
            return SchedulingErrors.AppointmentNotActive.ToProblem();
        }

        appointment.Approve(now);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await OneAsync(appointment, false, tenant, tenancy, billing, identity, cancellationToken));
    }

    private static async Task<Results<Ok<AppointmentResponse>, ProblemHttpResult>> DeclineAsync(
        Guid id, AppointmentReasonRequest request, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, IBillingApi billing,
        IIdentityApi identity, TimeProvider clock, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (await db.Appointments.FirstOrDefaultAsync(a => a.Id == id && a.ProviderGymUserId == tenant.GymUserId, cancellationToken) is not { } appointment)
        {
            return SchedulingErrors.AppointmentNotFound.ToProblem();
        }

        if (!appointment.CanBeAnswered(now))
        {
            return SchedulingErrors.AppointmentNotActive.ToProblem();
        }

        appointment.Decline(request.Reason, now);
        await db.SaveChangesAsync(cancellationToken);
        await RefundAsync(billing, appointment, now, cancellationToken);
        return TypedResults.Ok(await OneAsync(appointment, false, tenant, tenancy, billing, identity, cancellationToken));
    }

    private static async Task<Results<Ok<AppointmentResponse>, ProblemHttpResult>> CancelAsync(
        Guid id, AppointmentReasonRequest request, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, IBillingApi billing,
        IIdentityApi identity, TimeProvider clock, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var me = tenant.GymUserId!.Value;
        if (await db.Appointments.FirstOrDefaultAsync(a => a.Id == id, cancellationToken) is not { } appointment
            || !(appointment.MemberGymUserId == me || appointment.ProviderGymUserId == me || MayManage(tenant, appointment)))
        {
            return SchedulingErrors.AppointmentNotFound.ToProblem(); // someone else's appointment doesn't exist for a member
        }

        if (!appointment.IsActive || appointment.StartsAt <= now)
        {
            return SchedulingErrors.AppointmentNotActive.ToProblem();
        }

        // The use goes back when the gym's side cancels, for an unanswered request, or when the member cancels in time.
        var rules = await tenancy.GetBookingRulesAsync(tenant.GymId!.Value, cancellationToken);
        var refund = appointment.MemberGymUserId != me || appointment.Status == AppointmentStatus.Requested
            || BookingWindow.CancelsInTime(appointment.StartsAt, now, rules);
        appointment.Cancel(me, request.Reason, now);
        await db.SaveChangesAsync(cancellationToken);
        if (refund)
        {
            await RefundAsync(billing, appointment, now, cancellationToken);
        }

        return TypedResults.Ok(await OneAsync(appointment, appointment.MemberGymUserId == me, tenant, tenancy, billing, identity, cancellationToken));
    }

    private static async Task<Results<Ok<AppointmentResponse>, ProblemHttpResult>> FinishAsync(
        Guid id, FinishAppointmentRequest request, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, IBillingApi billing,
        IIdentityApi identity, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (await db.Appointments.FirstOrDefaultAsync(a => a.Id == id, cancellationToken) is not { } appointment
            || !(appointment.ProviderGymUserId == tenant.GymUserId || MayManage(tenant, appointment)))
        {
            return SchedulingErrors.AppointmentNotFound.ToProblem();
        }

        if (appointment.StartsAt > clock.GetUtcNow())
        {
            return SchedulingErrors.AppointmentNotStarted.ToProblem();
        }

        if (appointment.Status is not (AppointmentStatus.Confirmed or AppointmentStatus.Completed or AppointmentStatus.NoShow))
        {
            return SchedulingErrors.AppointmentNotActive.ToProblem();
        }

        appointment.Finish(request.Attended); // can be corrected
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await OneAsync(appointment, false, tenant, tenancy, billing, identity, cancellationToken));
    }

    // ---------- shared ----------

    private static bool MayManage(ITenantContext tenant, Appointment appointment) =>
        tenant.HasPermission(Permissions.ScheduleManage) && tenant.CanActAt(appointment.LocationId);

    /// <summary>The service, when the person offers it and members may book them; else null.</summary>
    public static async Task<ServiceInfo?> ProviderAsync(
        SchedulingDbContext db, ITenancyApi tenancy, IBillingApi billing, Guid gymId, Guid provider, Guid serviceId, CancellationToken cancellationToken)
    {
        var service = (await billing.GetServicesAsync(cancellationToken)).FirstOrDefault(s => s.Id == serviceId);
        if (service is not { IsActive: true, Kind: "Appointment" }
            || !await db.ServiceProviders.AnyAsync(p => p.ServiceId == serviceId && p.GymUserId == provider, cancellationToken))
        {
            return null;
        }

        var profile = (await tenancy.GetStaffProfilesAsync(gymId, [provider], cancellationToken)).FirstOrDefault();
        return profile is { IsBookable: true } ? service : null;
    }

    /// <summary>Free slots between two local dates: weekly hours minus active appointments and classes the person teaches.</summary>
    public static async Task<List<Slot>> FreeSlotsAsync(
        SchedulingDbContext db, ITenancyApi tenancy, Guid gymId, Guid provider, int minutes, DateOnly from, DateOnly to, DateTimeOffset now,
        CancellationToken cancellationToken, int? opensDaysBefore = null)
    {
        var hours = await db.Availability.AsNoTracking().Where(a => a.GymUserId == provider)
            .Select(a => new AvailableHours(a.LocationId, a.DayOfWeek, a.StartTimeLocal, a.EndTimeLocal, a.ValidFrom, a.ValidUntil))
            .ToListAsync(cancellationToken);
        var zones = new Dictionary<Guid, TimeZoneInfo>();
        foreach (var location in hours.Select(h => h.LocationId).Distinct())
        {
            zones[location] = TimeZoneInfo.FindSystemTimeZoneById(await tenancy.GetLocationTimeZoneAsync(gymId, location, cancellationToken) ?? "Europe/Skopje");
        }

        var rangeStart = new DateTimeOffset(from.AddDays(-1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var rangeEnd = new DateTimeOffset(to.AddDays(2).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var busy = await db.Appointments.AsNoTracking()
            .Where(a => a.ProviderGymUserId == provider && (a.Status == AppointmentStatus.Requested || a.Status == AppointmentStatus.Confirmed)
                && a.EndsAt > rangeStart && a.StartsAt < rangeEnd)
            .Select(a => new { a.StartsAt, a.EndsAt }).ToListAsync(cancellationToken);
        var classes = await db.ClassSessions.AsNoTracking()
            .Where(s => s.TrainerGymUserId == provider && s.Status == SessionStatus.Scheduled && s.EndsAt > rangeStart && s.StartsAt < rangeEnd)
            .Select(s => new { s.StartsAt, s.EndsAt }).ToListAsync(cancellationToken);
        var rules = await tenancy.GetBookingRulesAsync(gymId, cancellationToken);
        if (opensDaysBefore is { } days && days > rules.BookingOpensDaysBefore)
        {
            rules = rules with { BookingOpensDaysBefore = days }; // a weekly series (#188) books further ahead than single appointments
        }

        return AppointmentSlots.Compute(
            hours, [.. busy.Select(b => (b.StartsAt, b.EndsAt)), .. classes.Select(c => (c.StartsAt, c.EndsAt))], minutes, from, to,
            id => zones[id], now, rules);
    }

    private static Task LockProviderAsync(SchedulingDbContext db, Guid provider, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({provider.ToString()}, 0))", cancellationToken);

    private static Task<bool> TeachesAsync(SchedulingDbContext db, Guid provider, DateTimeOffset start, DateTimeOffset end, CancellationToken cancellationToken) =>
        db.ClassSessions.AnyAsync(s => s.TrainerGymUserId == provider && s.Status == SessionStatus.Scheduled && s.StartsAt < end && start < s.EndsAt, cancellationToken);

    /// <summary>Gives the use back to the plan (Billing does it once per appointment, so a retry is harmless).</summary>
    public static async Task RefundAsync(IBillingApi billing, Appointment appointment, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (appointment.MemberPlanId is { } plan)
        {
            await billing.RefundUsageAsync(plan, appointment.ServiceId, UsageReference, appointment.Id, now, cancellationToken);
        }
    }

    private static async Task<AppointmentResponse> OneAsync(
        Appointment appointment, bool forMember, ITenantContext tenant, ITenancyApi tenancy, IBillingApi billing, IIdentityApi identity,
        CancellationToken cancellationToken)
    {
        var rules = await tenancy.GetBookingRulesAsync(tenant.GymId!.Value, cancellationToken);
        return (await ToResponsesAsync([appointment], forMember, tenant, tenancy, billing, identity, rules, cancellationToken))[0];
    }

    public static async Task<List<AppointmentResponse>> ToResponsesAsync(
        IReadOnlyList<Appointment> rows, bool forMember, ITenantContext tenant, ITenancyApi tenancy, IBillingApi billing, IIdentityApi identity,
        BookingRules rules, CancellationToken cancellationToken)
    {
        var services = (await billing.GetServicesAsync(cancellationToken)).ToDictionary(s => s.Id, s => s.Name);
        var others = rows.Select(a => forMember ? a.ProviderGymUserId : a.MemberGymUserId).Distinct().ToList();
        var people = (await tenancy.GetGymUsersAsync(tenant.GymId!.Value, others, cancellationToken)).ToDictionary(p => p.Id, p => p.UserId);
        var contacts = (await identity.GetContactsAsync([.. people.Values], cancellationToken)).ToDictionary(c => c.UserId);
        return [.. rows.Select(a =>
        {
            var other = forMember ? a.ProviderGymUserId : a.MemberGymUserId;
            var contact = people.TryGetValue(other, out var userId) ? contacts.GetValueOrDefault(userId) : null;
            return new AppointmentResponse(
                a.Id, a.ServiceId, services.GetValueOrDefault(a.ServiceId, ""), a.LocationId, a.ProviderGymUserId, a.MemberGymUserId,
                contact?.FirstName ?? "", contact?.LastName ?? "", a.StartsAt, a.EndsAt, a.Status, a.Notes, a.RespondBy, a.CancellationReason,
                a.StartsAt.AddHours(-rules.CancellationCutoffHours), a.SeriesId);
        })];
    }
}
