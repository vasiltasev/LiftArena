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

namespace LiftArena.Scheduling.Features;

/// <param name="ServiceName">The facility service's name, when the space is a facility.</param>
internal sealed record SpaceResponse(
    Guid Id, Guid LocationId, string Name, int Capacity, Guid? ServiceId, string? ServiceName, int? SlotMinutes, int? SlotCapacity, bool IsActive)
{
    public static SpaceResponse From(Space s, IReadOnlyDictionary<Guid, ServiceInfo> services) => new(
        s.Id, s.LocationId, s.Name, s.Capacity, s.ServiceId, s.ServiceId is { } id && services.TryGetValue(id, out var svc) ? svc.Name : null,
        s.SlotMinutes, s.SlotCapacity, s.IsActive);
}

/// <param name="ServiceId">A Facility service (sauna, court) or null for a room used by classes.</param>
/// <param name="SlotMinutes">Required when the facility is booked in slots (5–480).</param>
/// <param name="SlotCapacity">Required when the facility is booked in slots (1 up to the capacity).</param>
/// <param name="IsActive">PUT only: true restores an archived space.</param>
internal sealed record SpaceRequest(string Name, int Capacity, Guid? ServiceId = null, int? SlotMinutes = null, int? SlotCapacity = null, bool? IsActive = null)
{
    public SpaceSettings ToSettings() => new(Name, Capacity, ServiceId, SlotMinutes, SlotCapacity);
}

internal sealed class SpaceRequestValidator : AbstractValidator<SpaceRequest>
{
    public SpaceRequestValidator()
    {
        RuleFor(r => r.Name).Must(n => !string.IsNullOrWhiteSpace(n)).WithErrorCode("common.required").MaximumLength(80).WithErrorCode("common.too_long");
        RuleFor(r => r.Capacity).InclusiveBetween(1, 1000).WithErrorCode(SchedulingErrors.CapacityInvalid);
    }
}

/// <summary>
/// Spaces per location (#120). Everyone at the gym reads them (the schedule shows where a class is); Owners and Managers
/// change them, Managers only at their own locations. DELETE archives; PUT with <c>isActive: true</c> restores.
/// </summary>
internal static class SpaceEndpoints
{
    public static void Map(RouteGroupBuilder gym)
    {
        gym.MapGet("/locations/{locationId:guid}/spaces", ListAsync).WithName("GetSpaces").WithTags("Scheduling")
            .WithSummary("A location's spaces (archived ones too with ?includeArchived=true)").RequirePermission(Permissions.ScheduleRead);

        gym.MapPost("/locations/{locationId:guid}/spaces", CreateAsync).WithName("CreateSpace").WithTags("Scheduling")
            .WithSummary("Add a space to a location").WithValidation<SpaceRequest>().RequirePermission(Permissions.ScheduleManage)
            .ProducesProblem(StatusCodes.Status404NotFound);

        gym.MapPut("/spaces/{id:guid}", UpdateAsync).WithName("UpdateSpace").WithTags("Scheduling")
            .WithSummary("Change a space").WithValidation<SpaceRequest>().RequirePermission(Permissions.ScheduleManage)
            .ProducesProblem(StatusCodes.Status404NotFound);

        gym.MapDelete("/spaces/{id:guid}", ArchiveAsync).WithName("ArchiveSpace").WithTags("Scheduling")
            .WithSummary("Archive a space (kept for history)").RequirePermission(Permissions.ScheduleManage)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<Ok<List<SpaceResponse>>> ListAsync(
        Guid locationId, SchedulingDbContext db, IBillingApi billing, CancellationToken cancellationToken, bool includeArchived = false)
    {
        var spaces = await db.Spaces.AsNoTracking()
            .Where(s => s.LocationId == locationId && (includeArchived || s.IsActive))
            .OrderByDescending(s => s.IsActive).ThenBy(s => s.Name)
            .ToListAsync(cancellationToken);
        var services = await ServicesAsync(billing, cancellationToken);
        return TypedResults.Ok(spaces.Select(s => SpaceResponse.From(s, services)).ToList());
    }

    private static async Task<Results<Created<SpaceResponse>, ProblemHttpResult>> CreateAsync(
        Guid locationId, SpaceRequest request, ITenantContext tenant, SchedulingDbContext db, ITenancyApi tenancy, IBillingApi billing,
        CancellationToken cancellationToken)
    {
        var gymId = tenant.GymId!.Value;
        if (!(await tenancy.GetActiveLocationIdsAsync(gymId, cancellationToken)).Contains(locationId))
        {
            return SchedulingErrors.LocationNotFound.ToProblem();
        }

        if (!tenant.CanActAt(locationId))
        {
            return AccessErrors.Forbidden.ToProblem();
        }

        var services = await ServicesAsync(billing, cancellationToken);
        var service = Lookup(services, request.ServiceId);
        if (SpaceRules.Check(request.ToSettings(), service) is { } problem)
        {
            return ValidationProblems.Field(problem.Field, problem.Code);
        }

        var space = Space.Create(gymId, locationId, request.ToSettings(), service);
        db.Spaces.Add(space);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created($"/api/v1/gyms/{gymId}/spaces/{space.Id}", SpaceResponse.From(space, services));
    }

    private static async Task<Results<Ok<SpaceResponse>, ProblemHttpResult>> UpdateAsync(
        Guid id, SpaceRequest request, ITenantContext tenant, SchedulingDbContext db, IBillingApi billing, CancellationToken cancellationToken)
    {
        if (await db.Spaces.FirstOrDefaultAsync(s => s.Id == id, cancellationToken) is not { } space)
        {
            return SchedulingErrors.SpaceNotFound.ToProblem();
        }

        if (!tenant.CanActAt(space.LocationId))
        {
            return AccessErrors.Forbidden.ToProblem();
        }

        var services = await ServicesAsync(billing, cancellationToken);
        var service = Lookup(services, request.ServiceId);
        if (SpaceRules.Check(request.ToSettings(), service) is { } problem)
        {
            return ValidationProblems.Field(problem.Field, problem.Code);
        }

        space.Change(request.ToSettings(), service);
        if (request.IsActive == true)
        {
            space.Restore();
        }

        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(SpaceResponse.From(space, services));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> ArchiveAsync(
        Guid id, ITenantContext tenant, SchedulingDbContext db, CancellationToken cancellationToken)
    {
        if (await db.Spaces.FirstOrDefaultAsync(s => s.Id == id, cancellationToken) is not { } space)
        {
            return SchedulingErrors.SpaceNotFound.ToProblem();
        }

        if (!tenant.CanActAt(space.LocationId))
        {
            return AccessErrors.Forbidden.ToProblem();
        }

        space.Archive();
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    internal static async Task<IReadOnlyDictionary<Guid, ServiceInfo>> ServicesAsync(IBillingApi billing, CancellationToken cancellationToken) =>
        (await billing.GetServicesAsync(cancellationToken)).ToDictionary(s => s.Id);

    internal static ServiceInfo? Lookup(IReadOnlyDictionary<Guid, ServiceInfo> services, Guid? id) =>
        id is { } serviceId && services.TryGetValue(serviceId, out var service) ? service : null;
}
