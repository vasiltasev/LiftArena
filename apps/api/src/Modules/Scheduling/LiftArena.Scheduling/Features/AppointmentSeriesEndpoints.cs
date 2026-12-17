using FluentValidation;
using LiftArena.Billing.Contracts;
using LiftArena.Identity.Contracts;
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

namespace LiftArena.Scheduling.Features;

/// <param name="StartsAt">The first appointment; the others follow at the same local time each week.</param>
internal sealed record SeriesPreviewRequest(Guid ServiceId, Guid ProviderGymUserId, DateTimeOffset StartsAt, int Weeks);

/// <param name="Free">The provider is free then (else the member skips it, or picks another time for that week).</param>
internal sealed record SeriesDate(DateTimeOffset StartsAt, bool Free);

/// <param name="Remaining">Uses the member's plan has left now (null = unlimited); fewer than the free dates means a warning.</param>
internal sealed record SeriesPreviewResponse(IReadOnlyList<SeriesDate> Dates, int? Remaining);

/// <param name="Dates">The dates to book: the preview's free ones, with skipped weeks left out or moved ones changed.</param>
internal sealed record SeriesRequest(Guid ServiceId, Guid ProviderGymUserId, IReadOnlyList<DateTimeOffset> Dates, string? Notes = null);

/// <param name="Code">Why a date wasn't booked (e.g. "scheduling.slot_unavailable", "scheduling.not_covered").</param>
internal sealed record SkippedDate(DateTimeOffset StartsAt, string Code);

internal sealed record SeriesResponse(Guid Id, IReadOnlyList<AppointmentResponse> Appointments, IReadOnlyList<SkippedDate> Skipped);

internal sealed class SeriesPreviewValidator : AbstractValidator<SeriesPreviewRequest>
{
    public SeriesPreviewValidator() => RuleFor(r => r.Weeks).InclusiveBetween(2, AppointmentSeriesEndpoints.MaxWeeks).WithErrorCode("scheduling.series_invalid");
}

internal sealed class SeriesValidator : AbstractValidator<SeriesRequest>
{
    public SeriesValidator()
    {
        RuleFor(r => r.Dates).Must(d => d is { Count: >= 1 and <= AppointmentSeriesEndpoints.MaxWeeks } && d.Distinct().Count() == d.Count)
            .WithErrorCode("scheduling.series_invalid");
        RuleFor(r => r.Notes).MaximumLength(500).WithErrorCode("common.too_long");
    }
}

/// <summary>
/// Recurring appointments (#188): "every Tuesday 7:00 for 8 weeks". The preview shows which dates are free and whether the
/// member's plan covers them all; the request books each date as an ordinary appointment (same slot rules, same
/// exclusion constraint, one use each) linked to the series. The provider approves or declines the whole series once;
/// either side can cancel the rest of it, with the normal refund rules per appointment.
/// </summary>
internal static class AppointmentSeriesEndpoints
{
    public const int MaxWeeks = 12;

    /// <summary>A series may reach this far ahead, past the gym's normal booking window.</summary>
    public const int SeriesDaysAhead = 7 * MaxWeeks + 7;

    public static void Map(RouteGroupBuilder gym)
    {
        gym.MapPost("/appointment-series/preview", PreviewAsync).WithName("PreviewAppointmentSeries").WithTags("Scheduling")
            .WithSummary("Which weekly dates are free, and how many uses the plan has left").WithValidation<SeriesPreviewRequest>()
            .RequirePermission(Permissions.BookingsOwn).ProducesProblem(StatusCodes.Status404NotFound);
        gym.MapPost("/appointment-series", RequestAsync).WithName("RequestAppointmentSeries").WithTags("Scheduling")
            .WithSummary("Book a weekly series (Idempotency-Key); dates that can't be booked are listed as skipped").WithValidation<SeriesRequest>()
            .WithIdempotency<SchedulingDbContext>().RequirePermission(Permissions.BookingsOwn)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        gym.MapGet("/appointment-series/{id:guid}", GetAsync).WithName("GetAppointmentSeries").WithTags("Scheduling")
            .WithSummary("A series and its appointments (member, provider)").RequirePermission(Permissions.BookingsOwn).ProducesProblem(StatusCodes.Status404NotFound);
        gym.MapPost("/appointment-series/{id:guid}/approve", (Guid id, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, IBillingApi billing, IIdentityApi identity, TimeProvider clock, CancellationToken ct) =>
                AnswerAsync(id, true, tenant, db, tenancy, billing, identity, clock, ct))
            .WithName("ApproveAppointmentSeries").WithTags("Scheduling").WithSummary("Approve every waiting appointment of a series (provider)")
            .RequirePermission(Permissions.BookingsOwn).ProducesProblem(StatusCodes.Status404NotFound);
        gym.MapPost("/appointment-series/{id:guid}/decline", (Guid id, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, IBillingApi billing, IIdentityApi identity, TimeProvider clock, CancellationToken ct) =>
                AnswerAsync(id, false, tenant, db, tenancy, billing, identity, clock, ct))
            .WithName("DeclineAppointmentSeries").WithTags("Scheduling").WithSummary("Decline every waiting appointment of a series (provider)")
            .RequirePermission(Permissions.BookingsOwn).ProducesProblem(StatusCodes.Status404NotFound);
        gym.MapPost("/appointment-series/{id:guid}/cancel", CancelRestAsync).WithName("CancelAppointmentSeries").WithTags("Scheduling")
            .WithSummary("Cancel the rest of a series (member or provider; refunds as for single appointments)")
            .RequirePermission(Permissions.BookingsOwn).ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<Results<Ok<SeriesPreviewResponse>, ProblemHttpResult>> PreviewAsync(
        SeriesPreviewRequest request, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, IBillingApi billing, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var gymId = tenant.GymId!.Value;
        if (await AppointmentEndpoints.ProviderAsync(db, tenancy, billing, gymId, request.ProviderGymUserId, request.ServiceId, cancellationToken) is not { } service)
        {
            return SchedulingErrors.ProviderNotFound.ToProblem();
        }

        var now = clock.GetUtcNow();
        var minutes = service.DurationMinutes ?? 60;
        var first = request.StartsAt.ToUniversalTime();
        var firstDay = DateOnly.FromDateTime(first.UtcDateTime);
        var slots = await AppointmentEndpoints.FreeSlotsAsync(
            db, tenancy, gymId, request.ProviderGymUserId, minutes, firstDay.AddDays(-1), firstDay.AddDays(7 * (request.Weeks - 1) + 1), now, cancellationToken,
            SeriesDaysAhead);
        // The provider's location (from the first date's slot, or any of theirs when that one is taken).
        var location = (slots.FirstOrDefault(s => s.StartsAt == first) ?? slots.FirstOrDefault())?.LocationId;
        var zone = location is { } l && await tenancy.GetLocationTimeZoneAsync(gymId, l, cancellationToken) is { } z
            ? TimeZoneInfo.FindSystemTimeZoneById(z) : TimeZoneInfo.FindSystemTimeZoneById("Europe/Skopje");

        // Same local time every week: 07:00 stays 07:00 across a daylight saving change.
        var localFirst = TimeZoneInfo.ConvertTime(first, zone).DateTime;
        var dates = Enumerable.Range(0, request.Weeks).Select(week =>
        {
            var local = DateTime.SpecifyKind(localFirst.AddDays(7 * week), DateTimeKind.Unspecified);
            var at = new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
            return new SeriesDate(at, slots.Any(s => s.StartsAt == at));
        }).ToList();

        int? remaining = location is { } loc ? await billing.RemainingAsync(tenant.GymUserId!.Value, service.Id, loc, first, cancellationToken) : 0;
        return TypedResults.Ok(new SeriesPreviewResponse(dates, remaining));
    }

    private static async Task<Results<Created<SeriesResponse>, ProblemHttpResult>> RequestAsync(
        SeriesRequest request, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, IBillingApi billing, IIdentityApi identity, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var gymId = tenant.GymId!.Value;
        var me = tenant.GymUserId!.Value;
        if (await AppointmentEndpoints.ProviderAsync(db, tenancy, billing, gymId, request.ProviderGymUserId, request.ServiceId, cancellationToken) is not { } service)
        {
            return SchedulingErrors.ProviderNotFound.ToProblem();
        }

        if (request.ProviderGymUserId == me)
        {
            return SchedulingErrors.OwnAppointment.ToProblem();
        }

        var series = AppointmentSeries.Create(gymId, service.Id, request.ProviderGymUserId, me, request.Dates.Count);
        db.AppointmentSeries.Add(series);
        await db.SaveChangesAsync(cancellationToken);

        var rules = await tenancy.GetBookingRulesAsync(gymId, cancellationToken);
        var booked = new List<Appointment>();
        var skipped = new List<SkippedDate>();
        foreach (var date in request.Dates.Order())
        {
            // Each date is booked on its own: one taken slot or a plan that runs out skips that date, not the series.
            var (appointment, problem) = await AppointmentEndpoints.TryBookAsync(
                db, tenancy, billing, gymId, me, request.ProviderGymUserId, service, date, request.Notes, series.Id, rules, clock.GetUtcNow(), cancellationToken);
            if (appointment is not null)
            {
                booked.Add(appointment);
            }
            else
            {
                skipped.Add(new SkippedDate(date, (problem?.ProblemDetails.Extensions.TryGetValue("code", out var code) == true ? code?.ToString() : null) ?? "scheduling.slot_unavailable"));
            }
        }

        if (booked.Count == 0)
        {
            db.AppointmentSeries.Remove(series);
            await db.SaveChangesAsync(cancellationToken);
            return BookingEndpoints.Problem(SchedulingErrors.SeriesNothingBooked, ("skipped", skipped.Select(s => s.Code).Distinct().ToList()));
        }

        var appointments = await AppointmentEndpoints.ToResponsesAsync(booked, forMember: true, tenant, tenancy, billing, identity, rules, cancellationToken);
        return TypedResults.Created($"/api/v1/gyms/{gymId}/appointment-series/{series.Id}", new SeriesResponse(series.Id, appointments, skipped));
    }

    private static async Task<Results<Ok<SeriesResponse>, ProblemHttpResult>> GetAsync(
        Guid id, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, IBillingApi billing, IIdentityApi identity, CancellationToken cancellationToken)
    {
        var me = tenant.GymUserId!.Value;
        if (await db.AppointmentSeries.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, cancellationToken) is not { } series
            || (series.MemberGymUserId != me && series.ProviderGymUserId != me))
        {
            return SchedulingErrors.SeriesNotFound.ToProblem();
        }

        return TypedResults.Ok(await ResponseAsync(series, me, tenant, db, tenancy, billing, identity, cancellationToken));
    }

    private static async Task<Results<Ok<SeriesResponse>, ProblemHttpResult>> AnswerAsync(
        Guid id, bool approve, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, IBillingApi billing, IIdentityApi identity, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var me = tenant.GymUserId!.Value;
        var now = clock.GetUtcNow();
        if (await db.AppointmentSeries.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id && s.ProviderGymUserId == me, cancellationToken) is not { } series)
        {
            return SchedulingErrors.SeriesNotFound.ToProblem();
        }

        var waiting = (await db.Appointments.Where(a => a.SeriesId == id && a.Status == AppointmentStatus.Requested).ToListAsync(cancellationToken))
            .Where(a => a.CanBeAnswered(now)).ToList();
        foreach (var appointment in waiting)
        {
            if (approve)
            {
                appointment.Approve(now);
            }
            else
            {
                appointment.Decline(null, now);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        if (!approve)
        {
            foreach (var appointment in waiting)
            {
                await AppointmentEndpoints.RefundAsync(billing, appointment, now, cancellationToken);
            }
        }

        return TypedResults.Ok(await ResponseAsync(series, me, tenant, db, tenancy, billing, identity, cancellationToken));
    }

    private static async Task<Results<Ok<SeriesResponse>, ProblemHttpResult>> CancelRestAsync(
        Guid id, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, IBillingApi billing, IIdentityApi identity, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var me = tenant.GymUserId!.Value;
        var now = clock.GetUtcNow();
        if (await db.AppointmentSeries.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, cancellationToken) is not { } series
            || (series.MemberGymUserId != me && series.ProviderGymUserId != me))
        {
            return SchedulingErrors.SeriesNotFound.ToProblem();
        }

        var rules = await tenancy.GetBookingRulesAsync(tenant.GymId!.Value, cancellationToken);
        var rest = (await db.Appointments.Where(a => a.SeriesId == id && a.StartsAt > now).ToListAsync(cancellationToken)).Where(a => a.IsActive).ToList();
        var refunds = new List<Appointment>();
        foreach (var appointment in rest)
        {
            // The same rule as one appointment: the provider's side or an unanswered request always refunds; the member in time.
            if (me != appointment.MemberGymUserId || appointment.Status == AppointmentStatus.Requested || BookingWindow.CancelsInTime(appointment.StartsAt, now, rules))
            {
                refunds.Add(appointment);
            }

            appointment.Cancel(me, null, now);
        }

        await db.SaveChangesAsync(cancellationToken);
        foreach (var appointment in refunds)
        {
            await AppointmentEndpoints.RefundAsync(billing, appointment, now, cancellationToken);
        }

        return TypedResults.Ok(await ResponseAsync(series, me, tenant, db, tenancy, billing, identity, cancellationToken));
    }

    private static async Task<SeriesResponse> ResponseAsync(
        AppointmentSeries series, Guid me, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, IBillingApi billing, IIdentityApi identity,
        CancellationToken cancellationToken)
    {
        var rows = await db.Appointments.AsNoTracking().Where(a => a.SeriesId == series.Id).OrderBy(a => a.StartsAt).ToListAsync(cancellationToken);
        var rules = await tenancy.GetBookingRulesAsync(tenant.GymId!.Value, cancellationToken);
        var responses = await AppointmentEndpoints.ToResponsesAsync(rows, forMember: series.MemberGymUserId == me, tenant, tenancy, billing, identity, rules, cancellationToken);
        return new SeriesResponse(series.Id, responses, []);
    }
}
