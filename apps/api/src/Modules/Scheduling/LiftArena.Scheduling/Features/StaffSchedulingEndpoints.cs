using System.Globalization;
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

internal sealed record OfferedServiceResponse(Guid ServiceId, string Name, int? DurationMinutes, bool RequiresApproval);

internal sealed record SetStaffServicesRequest(IReadOnlyList<Guid> ServiceIds);

/// <param name="StartTimeLocal">"HH:mm" in the location's time zone.</param>
/// <param name="EndTimeLocal">"HH:mm", later the same day.</param>
/// <param name="ValidFrom">First day these hours apply; null = already.</param>
/// <param name="ValidUntil">Last day; null = until changed.</param>
internal sealed record AvailabilityDto(Guid LocationId, DayOfWeek DayOfWeek, string StartTimeLocal, string EndTimeLocal, DateOnly? ValidFrom = null, DateOnly? ValidUntil = null)
{
    public static AvailabilityDto From(StaffAvailability a) => new(a.LocationId, a.DayOfWeek, Format(a.StartTimeLocal), Format(a.EndTimeLocal), a.ValidFrom, a.ValidUntil);

    public static bool TryParse(string? value, out TimeOnly time) =>
        TimeOnly.TryParseExact(value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    public static string Format(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);
}

/// <summary>The whole week at once: what's sent replaces what was there.</summary>
internal sealed record SetAvailabilityRequest(IReadOnlyList<AvailabilityDto> Intervals);

/// <param name="PhotoUrl">Short-lived link to the person's photo, or null.</param>
internal sealed record ProviderResponse(Guid GymUserId, string FirstName, string LastName, Uri? PhotoUrl, string? Bio, IReadOnlyList<string> Specialties);

internal sealed class SetStaffServicesValidator : AbstractValidator<SetStaffServicesRequest>
{
    public SetStaffServicesValidator() => RuleFor(r => r.ServiceIds).NotNull().WithErrorCode("common.required");
}

internal sealed class SetAvailabilityValidator : AbstractValidator<SetAvailabilityRequest>
{
    public SetAvailabilityValidator()
    {
        RuleFor(r => r.Intervals).NotNull().WithErrorCode("common.required");
        RuleForEach(r => r.Intervals).ChildRules(i =>
        {
            i.RuleFor(x => x.DayOfWeek).IsInEnum().WithErrorCode(SchedulingErrors.AvailabilityTimeInvalid);
            i.RuleFor(x => x.StartTimeLocal).Must(t => AvailabilityDto.TryParse(t, out _)).WithErrorCode(SchedulingErrors.AvailabilityTimeInvalid);
            i.RuleFor(x => x.EndTimeLocal).Must(t => AvailabilityDto.TryParse(t, out _)).WithErrorCode(SchedulingErrors.AvailabilityTimeInvalid);
        });
    }
}

/// <summary>
/// What a staff member offers and when they work (#121): which appointment services they give, their weekly hours per
/// location, and the list members choose a provider from. Everyone at the gym reads them; the person changes their own,
/// Owners and Managers anyone's (the same rule as the staff profile).
/// </summary>
internal static class StaffSchedulingEndpoints
{
    public static void Map(RouteGroupBuilder gym)
    {
        var staff = gym.MapGroup("/staff").WithTags("Staff");

        staff.MapGet("/{gymUserId:guid}/services", ServicesAsync).WithName("GetStaffServices")
            .WithSummary("The appointment services a staff member offers").RequirePermission(Permissions.ScheduleRead)
            .ProducesProblem(StatusCodes.Status404NotFound);

        staff.MapPut("/{gymUserId:guid}/services", SetServicesAsync).WithName("SetStaffServices")
            .WithSummary("Replace the appointment services a staff member offers (self, Owner, Manager)")
            .WithValidation<SetStaffServicesRequest>().RequirePermission(Permissions.GymRead)
            .ProducesProblem(StatusCodes.Status404NotFound);

        staff.MapGet("/{gymUserId:guid}/availability", AvailabilityAsync).WithName("GetStaffAvailability")
            .WithSummary("A staff member's weekly hours per location").RequirePermission(Permissions.ScheduleRead)
            .ProducesProblem(StatusCodes.Status404NotFound);

        staff.MapPut("/{gymUserId:guid}/availability", SetAvailabilityAsync).WithName("SetStaffAvailability")
            .WithSummary("Replace a staff member's weekly hours (self, Owner, Manager)")
            .WithValidation<SetAvailabilityRequest>().RequirePermission(Permissions.GymRead)
            .ProducesProblem(StatusCodes.Status404NotFound);

        gym.MapGet("/appointment-services", AppointmentServicesAsync).WithName("GetAppointmentServices").WithTags("Scheduling")
            .WithSummary("Appointment services members can book: active, with at least one bookable provider").RequirePermission(Permissions.ScheduleRead);

        gym.MapGet("/services/{serviceId:guid}/providers", ProvidersAsync).WithName("GetServiceProviders").WithTags("Scheduling")
            .WithSummary("Who members can book for an appointment service").RequirePermission(Permissions.ScheduleRead)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    /// <summary>One's own, or anyone's with <see cref="Permissions.StaffEditProfile"/> (Owners, Managers).</summary>
    private static bool MayEdit(ITenantContext tenant, Guid gymUserId) =>
        tenant.GymUserId == gymUserId || tenant.HasPermission(Permissions.StaffEditProfile);

    private static async Task<Results<Ok<List<OfferedServiceResponse>>, ProblemHttpResult>> ServicesAsync(
        Guid gymUserId, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, IBillingApi billing, CancellationToken cancellationToken)
    {
        if (await tenancy.GetStaffLocationIdsAsync(tenant.GymId!.Value, gymUserId, cancellationToken) is null)
        {
            return SchedulingErrors.StaffNotFound.ToProblem();
        }

        return TypedResults.Ok(await OfferedAsync(db, billing, gymUserId, cancellationToken));
    }

    private static async Task<Results<Ok<List<OfferedServiceResponse>>, ProblemHttpResult>> SetServicesAsync(
        Guid gymUserId, SetStaffServicesRequest request, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, IBillingApi billing,
        CancellationToken cancellationToken)
    {
        var gymId = tenant.GymId!.Value;
        if (await tenancy.GetStaffLocationIdsAsync(gymId, gymUserId, cancellationToken) is null)
        {
            return SchedulingErrors.StaffNotFound.ToProblem();
        }

        if (!MayEdit(tenant, gymUserId))
        {
            return AccessErrors.Forbidden.ToProblem();
        }

        var services = (await billing.GetServicesAsync(cancellationToken)).ToDictionary(s => s.Id);
        var wanted = request.ServiceIds.Distinct().ToList();
        if (wanted.Any(id => !services.TryGetValue(id, out var s) || s is not { IsActive: true, Kind: "Appointment" }))
        {
            return ValidationProblems.Field("serviceIds", SchedulingErrors.ServiceNotAppointment);
        }

        var current = await db.ServiceProviders.Where(p => p.GymUserId == gymUserId).ToListAsync(cancellationToken);
        db.ServiceProviders.RemoveRange(current.Where(p => !wanted.Contains(p.ServiceId)));
        db.ServiceProviders.AddRange(wanted.Where(id => current.All(p => p.ServiceId != id)).Select(id => StaffService.For(gymId, id, gymUserId)));
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await OfferedAsync(db, billing, gymUserId, cancellationToken));
    }

    private static async Task<Results<Ok<List<AvailabilityDto>>, ProblemHttpResult>> AvailabilityAsync(
        Guid gymUserId, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, CancellationToken cancellationToken)
    {
        if (await tenancy.GetStaffLocationIdsAsync(tenant.GymId!.Value, gymUserId, cancellationToken) is null)
        {
            return SchedulingErrors.StaffNotFound.ToProblem();
        }

        return TypedResults.Ok(await WeekAsync(db, gymUserId, cancellationToken));
    }

    private static async Task<Results<Ok<List<AvailabilityDto>>, ProblemHttpResult>> SetAvailabilityAsync(
        Guid gymUserId, SetAvailabilityRequest request, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, CancellationToken cancellationToken)
    {
        var gymId = tenant.GymId!.Value;
        if (await tenancy.GetStaffLocationIdsAsync(gymId, gymUserId, cancellationToken) is not { } workLocations)
        {
            return SchedulingErrors.StaffNotFound.ToProblem();
        }

        if (!MayEdit(tenant, gymUserId))
        {
            return AccessErrors.Forbidden.ToProblem();
        }

        var intervals = request.Intervals.Select(i =>
        {
            AvailabilityDto.TryParse(i.StartTimeLocal, out var start);
            AvailabilityDto.TryParse(i.EndTimeLocal, out var end);
            return new AvailabilityInterval(i.LocationId, i.DayOfWeek, start, end, i.ValidFrom, i.ValidUntil);
        }).ToList();
        if (AvailabilityRules.Check(intervals, workLocations) is { } code)
        {
            return ValidationProblems.Field("intervals", code);
        }

        // Rows at locations the person no longer works at are kept out of the new week too: the week sent is the truth.
        db.Availability.RemoveRange(await db.Availability.Where(a => a.GymUserId == gymUserId).ToListAsync(cancellationToken));
        db.Availability.AddRange(intervals.Select(i => StaffAvailability.From(gymId, gymUserId, i)));
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await WeekAsync(db, gymUserId, cancellationToken));
    }

    private static async Task<Results<Ok<List<ProviderResponse>>, ProblemHttpResult>> ProvidersAsync(
        Guid serviceId, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, IBillingApi billing, IIdentityApi identity,
        CancellationToken cancellationToken)
    {
        var service = (await billing.GetServicesAsync(cancellationToken)).FirstOrDefault(s => s.Id == serviceId);
        if (service is not { IsActive: true, Kind: "Appointment" })
        {
            return SchedulingErrors.ServiceNotFound.ToProblem();
        }

        var ids = await db.ServiceProviders.AsNoTracking().Where(p => p.ServiceId == serviceId).Select(p => p.GymUserId).ToListAsync(cancellationToken);
        var bookable = (await tenancy.GetStaffProfilesAsync(tenant.GymId!.Value, ids, cancellationToken)).Where(p => p.IsBookable);
        var providers = new List<ProviderResponse>();
        foreach (var profile in bookable)
        {
            var person = await identity.GetProfileAsync(profile.UserId, cancellationToken);
            if (person is not null)
            {
                providers.Add(new ProviderResponse(profile.GymUserId, person.FirstName, person.LastName, person.PhotoUrl, profile.Bio, profile.Specialties));
            }
        }

        return TypedResults.Ok(providers.OrderBy(p => p.FirstName, StringComparer.CurrentCultureIgnoreCase).ThenBy(p => p.LastName, StringComparer.CurrentCultureIgnoreCase).ToList());
    }

    private static async Task<Ok<List<OfferedServiceResponse>>> AppointmentServicesAsync(
        ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, IBillingApi billing, CancellationToken cancellationToken)
    {
        var offered = await db.ServiceProviders.AsNoTracking().Select(p => new { p.ServiceId, p.GymUserId }).ToListAsync(cancellationToken);
        var bookable = (await tenancy.GetStaffProfilesAsync(tenant.GymId!.Value, [.. offered.Select(o => o.GymUserId).Distinct()], cancellationToken))
            .Where(p => p.IsBookable).Select(p => p.GymUserId).ToHashSet();
        var withProvider = offered.Where(o => bookable.Contains(o.GymUserId)).Select(o => o.ServiceId).ToHashSet();
        var services = (await billing.GetServicesAsync(cancellationToken)).Where(s => s is { IsActive: true, Kind: "Appointment" } && withProvider.Contains(s.Id));
        return TypedResults.Ok(services.OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(s => new OfferedServiceResponse(s.Id, s.Name, s.DurationMinutes, s.RequiresApproval)).ToList());
    }

    private static async Task<List<OfferedServiceResponse>> OfferedAsync(SchedulingDbContext db, IBillingApi billing, Guid gymUserId, CancellationToken cancellationToken)
    {
        var ids = await db.ServiceProviders.AsNoTracking().Where(p => p.GymUserId == gymUserId).Select(p => p.ServiceId).ToListAsync(cancellationToken);
        var services = (await billing.GetServicesAsync(cancellationToken)).Where(s => ids.Contains(s.Id) && s.IsActive);
        return [.. services.OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).Select(s => new OfferedServiceResponse(s.Id, s.Name, s.DurationMinutes, s.RequiresApproval))];
    }

    /// <summary>Monday first (the week as the gym's people count it), then by start time.</summary>
    private static async Task<List<AvailabilityDto>> WeekAsync(SchedulingDbContext db, Guid gymUserId, CancellationToken cancellationToken)
    {
        var rows = await db.Availability.AsNoTracking().Where(a => a.GymUserId == gymUserId).ToListAsync(cancellationToken);
        return [.. rows.OrderBy(a => ((int)a.DayOfWeek + 6) % 7).ThenBy(a => a.StartTimeLocal).ThenBy(a => a.ValidFrom).Select(AvailabilityDto.From)];
    }
}
