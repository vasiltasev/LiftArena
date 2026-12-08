using System.Globalization;
using FluentValidation;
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

internal sealed record HoursDto(Weekday DayOfWeek, string OpensTimeLocal, string ClosesTimeLocal);

internal sealed record LocationResponse(
    Guid Id, string Name, string? Address, string? City, string TimeZone, int? MaxCapacity, bool IsActive, IReadOnlyList<HoursDto> Hours)
{
    public static LocationResponse From(Location l) => new(
        l.Id, l.Name, l.Address, l.City, l.TimeZone, l.MaxCapacity, l.IsActive,
        [.. l.Hours.OrderBy(h => h.DayOfWeek).Select(h => new HoursDto(h.DayOfWeek, Format(h.OpensTimeLocal), Format(h.ClosesTimeLocal)))]);

    private static string Format(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);
}

internal sealed record CreateLocationRequest(string Name, string? Address, string? City, string TimeZone, int? MaxCapacity);

/// <summary>PATCH: only the fields sent change. <c>maxCapacity: 0</c> removes the limit.</summary>
internal sealed record UpdateLocationRequest(string? Name, string? Address, string? City, string? TimeZone, int? MaxCapacity, bool? IsActive);

/// <summary>The whole week at once; days not listed are closed. Times are "HH:mm" in the location's time zone.</summary>
internal sealed record SetLocationHoursRequest(IReadOnlyList<HoursDto> Days);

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
        RuleFor(r => r.Days).NotNull().WithErrorCode("common.required")
            .Must(days => days.Select(d => d.DayOfWeek).Distinct().Count() == days.Count).WithErrorCode(TenancyErrors.HoursInvalid);
        RuleForEach(r => r.Days).Must(d =>
                LocationRules.TryParseTime(d.OpensTimeLocal, out var opens) && LocationRules.TryParseTime(d.ClosesTimeLocal, out var closes) && opens < closes)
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

        locations.MapPatch("/{id:guid}", UpdateAsync).WithName("UpdateLocation").WithSummary("Edit a location (send only what changes)")
            .WithValidation<UpdateLocationRequest>().RequirePermission(Permissions.LocationsManage).ProducesProblem(StatusCodes.Status404NotFound);

        locations.MapDelete("/{id:guid}", DeactivateAsync).WithName("DeactivateLocation")
            .WithSummary("Close a location (kept for history, hidden from new bookings)")
            .RequirePermission(Permissions.LocationsManage).ProducesProblem(StatusCodes.Status404NotFound);

        locations.MapPut("/{id:guid}/hours", SetHoursAsync).WithName("SetLocationHours").WithSummary("Replace the weekly opening hours")
            .WithValidation<SetLocationHoursRequest>().RequirePermission(Permissions.LocationHoursEdit).ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<Ok<List<LocationResponse>>> ListAsync(TenancyDbContext db, CancellationToken cancellationToken)
    {
        var locations = await db.Locations.AsNoTracking().Include(l => l.Hours)
            .OrderByDescending(l => l.IsActive).ThenBy(l => l.Name).ToListAsync(cancellationToken);
        return TypedResults.Ok(locations.Select(LocationResponse.From).ToList());
    }

    private static async Task<Created<LocationResponse>> CreateAsync(
        CreateLocationRequest request, ITenantContext tenant, TenancyDbContext db, CancellationToken cancellationToken)
    {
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
        Guid id, UpdateLocationRequest request, TenancyDbContext db, CancellationToken cancellationToken)
    {
        if (await FindAsync(db, id, cancellationToken) is not { } location)
        {
            return TenancyErrors.LocationNotFound.ToProblem();
        }

        location.Update(request.Name, request.Address, request.City, request.TimeZone, request.MaxCapacity, request.IsActive);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(LocationResponse.From(location));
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
        Guid id, SetLocationHoursRequest request, ITenantContext tenant, TenancyDbContext db, CancellationToken cancellationToken)
    {
        if (await FindAsync(db, id, cancellationToken) is not { } location)
        {
            return TenancyErrors.LocationNotFound.ToProblem();
        }

        // Permission says "may edit hours"; location scope says "here". A Manager of Centar can't change Aerodrom.
        if (!tenant.CanActAt(location.Id))
        {
            return AccessErrors.Forbidden.ToProblem();
        }

        location.SetHours(request.Days.Select(d =>
        {
            LocationRules.TryParseTime(d.OpensTimeLocal, out var opens);
            LocationRules.TryParseTime(d.ClosesTimeLocal, out var closes);
            return (d.DayOfWeek, opens, closes);
        }));
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(LocationResponse.From(location));
    }

    private static Task<Location?> FindAsync(TenancyDbContext db, Guid id, CancellationToken cancellationToken) =>
        db.Locations.Include(l => l.Hours).FirstOrDefaultAsync(l => l.Id == id, cancellationToken);
}
