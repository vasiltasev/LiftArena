using System.Globalization;
using FluentValidation;
using LiftArena.Billing.Contracts;
using LiftArena.SharedKernel.Authorization;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.SharedKernel.Web;
using LiftArena.Tenancy.Domain;
using LiftArena.Tenancy.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Tenancy.Features;

/// <summary>"HH:mm" local times. Closing at or before opening = the next day (18:00–02:00); 00:00–00:00 = open 24 hours.</summary>
internal sealed record IntervalDto(string OpensTimeLocal, string ClosesTimeLocal);

/// <summary>One weekday's intervals (split hours: several). Days without intervals are closed.</summary>
internal sealed record DayHoursDto(Weekday DayOfWeek, IReadOnlyList<IntervalDto> Intervals);

/// <param name="Version">Send it back as If-Match when editing the location or its hours (code review item 22).</param>
internal sealed record LocationResponse(
    Guid Id, string Name, string? Address, string? City, string TimeZone, int? MaxCapacity, bool IsActive, IReadOnlyList<DayHoursDto> Hours, uint Version)
{
    public static LocationResponse From(Location l) => new(
        l.Id, l.Name, l.Address, l.City, l.TimeZone, l.MaxCapacity, l.IsActive,
        [.. l.Hours
            .GroupBy(h => h.DayOfWeek)
            .OrderBy(day => day.Key)
            .Select(day => new DayHoursDto(
                day.Key,
                [.. day.OrderBy(h => h.OpensTimeLocal).Select(h => new IntervalDto(Format(h.OpensTimeLocal), Format(h.ClosesTimeLocal)))]))],
        l.Version);

    private static string Format(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);
}

internal sealed record CreateLocationRequest(string Name, string? Address, string? City, string TimeZone, int? MaxCapacity);

/// <summary>PATCH: only the fields sent change. <c>maxCapacity: 0</c> removes the limit.</summary>
internal sealed record UpdateLocationRequest(string? Name, string? Address, string? City, string? TimeZone, int? MaxCapacity, bool? IsActive);

/// <summary>The whole week at once; days not listed (or with no intervals) are closed. Times in the location's time zone.</summary>
internal sealed record SetLocationHoursRequest(IReadOnlyList<DayHoursDto> Days);

internal static class LocationRules
{
    /// <summary>IANA names only ("Europe/Skopje"), not Windows names: the apps and Postgres all speak IANA.</summary>
    public static bool IsIanaTimeZone(string? id) =>
        !string.IsNullOrWhiteSpace(id) && TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out _);

    public static bool TryParseTime(string? value, out TimeOnly time) =>
        TimeOnly.TryParseExact(value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
}

internal sealed class CreateLocationValidator : AbstractValidator<CreateLocationRequest>
{
    public CreateLocationValidator()
    {
        RuleFor(r => r.Name).NotEmpty().WithErrorCode("common.required").MaximumLength(100).WithErrorCode("common.too_long");
        RuleFor(r => r.Address).MaximumLength(200).WithErrorCode("common.too_long");
        RuleFor(r => r.City).MaximumLength(100).WithErrorCode("common.too_long");
        RuleFor(r => r.TimeZone).Must(LocationRules.IsIanaTimeZone).WithErrorCode(TenancyErrors.TimeZoneInvalid);
        RuleFor(r => r.MaxCapacity).InclusiveBetween(1, 100_000).WithErrorCode(TenancyErrors.CapacityInvalid).When(r => r.MaxCapacity is not null);
    }
}

internal sealed class UpdateLocationValidator : AbstractValidator<UpdateLocationRequest>
{
    public UpdateLocationValidator()
    {
        RuleFor(r => r.Name).NotEmpty().WithErrorCode("common.required").MaximumLength(100).WithErrorCode("common.too_long").When(r => r.Name is not null);
        RuleFor(r => r.Address).MaximumLength(200).WithErrorCode("common.too_long");
        RuleFor(r => r.City).MaximumLength(100).WithErrorCode("common.too_long");
        RuleFor(r => r.TimeZone).Must(LocationRules.IsIanaTimeZone).WithErrorCode(TenancyErrors.TimeZoneInvalid).When(r => r.TimeZone is not null);
        RuleFor(r => r.MaxCapacity).InclusiveBetween(0, 100_000).WithErrorCode(TenancyErrors.CapacityInvalid).When(r => r.MaxCapacity is not null);
    }
}

internal sealed class SetLocationHoursValidator : AbstractValidator<SetLocationHoursRequest>
{
    public SetLocationHoursValidator()
    {
        // Shape only: each day once, times readable. Overlaps and the per-day limit are domain rules (OpeningHours).
        RuleFor(r => r.Days).NotNull().WithErrorCode("common.required")
            .Must(days => days.Select(d => d.DayOfWeek).Distinct().Count() == days.Count).WithErrorCode(TenancyErrors.HoursInvalid);
        RuleForEach(r => r.Days).Must(d => d.Intervals is not null && d.Intervals.All(i =>
                LocationRules.TryParseTime(i.OpensTimeLocal, out _) && LocationRules.TryParseTime(i.ClosesTimeLocal, out _)))
            .WithErrorCode(TenancyErrors.HoursInvalid);
    }
}

/// <summary>
/// Locations and their opening hours (#24). Who may do what comes from the permissions (#25): every staff member sees
/// the locations, the Owner adds and edits them, and Owner or Manager set the hours, a Manager only at their own
/// locations. Locations of another gym can't be found at all (query filter + RLS), so they answer 404.
/// </summary>
internal static class LocationEndpoints
{
    public static void Map(RouteGroupBuilder gym)
    {
        var locations = gym.MapGroup("/locations").WithTags("Locations");

        locations.MapGet("/", ListAsync).WithName("GetLocations").WithSummary("Locations of this gym")
            .RequirePermission(Permissions.LocationsRead);

        locations.MapPost("/", CreateAsync).WithName("CreateLocation").WithSummary("Add a location")
            .WithValidation<CreateLocationRequest>().RequirePermission(Permissions.LocationsManage);

        locations.MapGet("/{id:guid}", GetAsync).WithName("GetLocation").WithSummary("One location with its hours")
            .RequirePermission(Permissions.LocationsRead).ProducesProblem(StatusCodes.Status404NotFound);

        locations.MapPatch("/{id:guid}", UpdateAsync).WithName("UpdateLocation").WithSummary("Edit a location (send only what changes; If-Match)")
            .WithValidation<UpdateLocationRequest>().RequirePermission(Permissions.LocationsManage).ProducesProblem(StatusCodes.Status404NotFound);

        locations.MapDelete("/{id:guid}", DeactivateAsync).WithName("DeactivateLocation")
            .WithSummary("Close a location (kept for history, hidden from new bookings)")
            .RequirePermission(Permissions.LocationsManage).ProducesProblem(StatusCodes.Status404NotFound);

        locations.MapPut("/{id:guid}/hours", SetHoursAsync).WithName("SetLocationHours").WithSummary("Replace the weekly opening hours (If-Match)")
            .WithValidation<SetLocationHoursRequest>().RequirePermission(Permissions.LocationHoursEdit).ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<Ok<List<LocationResponse>>> ListAsync(TenancyDbContext db, CancellationToken cancellationToken)
    {
        var locations = await db.Locations.AsNoTracking().Include(l => l.Hours)
            .OrderByDescending(l => l.IsActive).ThenBy(l => l.Name).ToListAsync(cancellationToken);
        return TypedResults.Ok(locations.Select(LocationResponse.From).ToList());
    }

    private static async Task<Results<Created<LocationResponse>, ProblemHttpResult>> CreateAsync(
        CreateLocationRequest request, ITenantContext tenant, TenancyDbContext db, IBillingApi billing, CancellationToken cancellationToken)
    {
        if (await PlanLimits.CheckLocationAsync(db, billing, tenant.GymId!.Value, cancellationToken) is { } limit)
        {
            return limit.ToProblem();
        }

        var location = Location.Open(tenant.GymId!.Value, request.Name, request.Address, request.City, request.TimeZone, request.MaxCapacity);
        db.Locations.Add(location);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created($"/api/v1/gyms/{tenant.GymId}/locations/{location.Id}", LocationResponse.From(location));
    }

    private static async Task<Results<Ok<LocationResponse>, ProblemHttpResult>> GetAsync(Guid id, TenancyDbContext db, CancellationToken cancellationToken) =>
        await FindAsync(db, id, cancellationToken) is { } location
            ? TypedResults.Ok(LocationResponse.From(location))
            : TenancyErrors.LocationNotFound.ToProblem();

    private static async Task<Results<Ok<LocationResponse>, ProblemHttpResult>> UpdateAsync(
        Guid id, UpdateLocationRequest request, ITenantContext tenant, TenancyDbContext db, IBillingApi billing, HttpRequest http, CancellationToken cancellationToken)
    {
        if (!ETags.TryReadIfMatch(http, out var expected))
        {
            return ETags.Missing.ToProblem();
        }

        if (await FindAsync(db, id, cancellationToken) is not { } location)
        {
            return TenancyErrors.LocationNotFound.ToProblem();
        }

        if (location.Version != expected)
        {
            return ETags.Stale.ToProblem(); // someone else saved it since this person loaded it
        }

        // Reopening a closed location counts against the plan like adding one.
        if (request.IsActive == true && !location.IsActive && await PlanLimits.CheckLocationAsync(db, billing, tenant.GymId!.Value, cancellationToken) is { } limit)
        {
            return limit.ToProblem();
        }

        location.Update(request.Name, request.Address, request.City, request.TimeZone, request.MaxCapacity, request.IsActive);
        return await SaveVersionedAsync(db, location, expected, http, cancellationToken);
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeactivateAsync(Guid id, TenancyDbContext db, CancellationToken cancellationToken)
    {
        if (await FindAsync(db, id, cancellationToken) is not { } location)
        {
            return TenancyErrors.LocationNotFound.ToProblem();
        }

        location.Deactivate();
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<LocationResponse>, ProblemHttpResult>> SetHoursAsync(
        Guid id, SetLocationHoursRequest request, ITenantContext tenant, TenancyDbContext db, HttpRequest http, CancellationToken cancellationToken)
    {
        if (!ETags.TryReadIfMatch(http, out var expected))
        {
            return ETags.Missing.ToProblem();
        }

        if (await FindAsync(db, id, cancellationToken) is not { } location)
        {
            return TenancyErrors.LocationNotFound.ToProblem();
        }

        if (location.Version != expected)
        {
            return ETags.Stale.ToProblem();
        }

        // Permission says "may edit hours"; location scope says "here". A Manager of Centar can't change Aerodrom.
        if (!tenant.CanActAt(location.Id))
        {
            return AccessErrors.Forbidden.ToProblem();
        }

        var intervals = request.Days
            .SelectMany(d => d.Intervals.Select(i =>
            {
                LocationRules.TryParseTime(i.OpensTimeLocal, out var opens);
                LocationRules.TryParseTime(i.ClosesTimeLocal, out var closes);
                return new OpeningInterval(d.DayOfWeek, opens, closes);
            }))
            .ToList();

        var result = location.SetHours(intervals);
        if (result.IsFailure)
        {
            return result.Error.ToProblem();
        }

        db.Entry(location).State = EntityState.Modified; // hours are child rows: touch the location so its version moves too
        return await SaveVersionedAsync(db, location, expected, http, cancellationToken);
    }

    /// <summary>
    /// Saves with the version the person saw as the expected one: Postgres updates the row only while xmin still matches,
    /// so of two people saving at once, the second gets 412 instead of silently overwriting the first.
    /// </summary>
    private static async Task<Results<Ok<LocationResponse>, ProblemHttpResult>> SaveVersionedAsync(
        TenancyDbContext db, Location location, uint expected, HttpRequest http, CancellationToken cancellationToken)
    {
        db.Entry(location).Property(l => l.Version).OriginalValue = expected;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ETags.Stale.ToProblem();
        }

        ETags.Set(http.HttpContext.Response, location.Version);
        return TypedResults.Ok(LocationResponse.From(location));
    }

    private static Task<Location?> FindAsync(TenancyDbContext db, Guid id, CancellationToken cancellationToken) =>
        db.Locations.Include(l => l.Hours).FirstOrDefaultAsync(l => l.Id == id, cancellationToken);
}
