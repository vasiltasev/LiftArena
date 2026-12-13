using FluentValidation;
using LiftArena.Billing.Domain;
using LiftArena.Billing.Persistence;
using LiftArena.Scheduling.Contracts;
using LiftArena.SharedKernel.Authorization;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.SharedKernel.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Billing.Features;

internal sealed record ServiceResponse(
    Guid Id, string Name, ServiceKind Kind, string? Description, bool RequiresApproval, int? DurationMinutes, bool RequiresBooking, bool IsActive)
{
    public static ServiceResponse From(Service s) =>
        new(s.Id, s.Name, s.Kind, s.Description, s.RequiresApproval, s.DurationMinutes, s.RequiresBooking, s.IsActive);
}

/// <param name="RequiresApproval">Appointment only (ignored for other kinds).</param>
/// <param name="DurationMinutes">Appointment only; default 60.</param>
/// <param name="RequiresBooking">Facility only: slots (true) or walk-in (false).</param>
internal sealed record CreateServiceRequest(
    string Name, ServiceKind Kind, string? Description, bool RequiresApproval = false, int? DurationMinutes = null, bool RequiresBooking = false);

/// <summary>Everything but the kind, which can't change. <c>isActive: true</c> restores an archived service.</summary>
internal sealed record UpdateServiceRequest(
    string Name, string? Description, bool RequiresApproval = false, int? DurationMinutes = null, bool RequiresBooking = false, bool? IsActive = null);

internal sealed class CreateServiceValidator : AbstractValidator<CreateServiceRequest>
{
    public CreateServiceValidator()
    {
        RuleFor(r => r.Name).Must(n => !string.IsNullOrWhiteSpace(n)).WithErrorCode("common.required").MaximumLength(100).WithErrorCode("common.too_long");
        RuleFor(r => r.Description).MaximumLength(500).WithErrorCode("common.too_long");
        RuleFor(r => r.DurationMinutes).InclusiveBetween(5, 480).WithErrorCode(BillingErrors.DurationInvalid).When(r => r.DurationMinutes is not null);
        RuleFor(r => r.Kind).IsInEnum().WithErrorCode(BillingErrors.KindInvalid);
    }
}

internal sealed class UpdateServiceValidator : AbstractValidator<UpdateServiceRequest>
{
    public UpdateServiceValidator()
    {
        RuleFor(r => r.Name).Must(n => !string.IsNullOrWhiteSpace(n)).WithErrorCode("common.required").MaximumLength(100).WithErrorCode("common.too_long");
        RuleFor(r => r.Description).MaximumLength(500).WithErrorCode("common.too_long");
        RuleFor(r => r.DurationMinutes).InclusiveBetween(5, 480).WithErrorCode(BillingErrors.DurationInvalid).When(r => r.DurationMinutes is not null);
    }
}

/// <summary>
/// The service catalog (#30, ADR 0003): what the gym provides, which offers then package with limits. Every staff
/// member sees it (front desk sells offers made of these), Owners and Managers change it.
/// </summary>
internal static class ServiceEndpoints
{
    public static void Map(RouteGroupBuilder gym)
    {
        var services = gym.MapGroup("/services").WithTags("Catalog");

        services.MapGet("/", ListAsync).WithName("GetServices").WithSummary("The gym's services (archived ones too with ?includeArchived=true)")
            .RequirePermission(Permissions.CatalogRead);

        services.MapPost("/", CreateAsync).WithName("CreateService").WithSummary("Add a service")
            .WithValidation<CreateServiceRequest>().RequirePermission(Permissions.CatalogManage);

        services.MapPut("/{id:guid}", UpdateAsync).WithName("UpdateService").WithSummary("Change a service (not its kind)")
            .WithValidation<UpdateServiceRequest>().RequirePermission(Permissions.CatalogManage)
            .ProducesProblem(StatusCodes.Status404NotFound);

        services.MapDelete("/{id:guid}", ArchiveAsync).WithName("ArchiveService").WithSummary("Archive a service (kept for history)")
            .RequirePermission(Permissions.CatalogManage)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<Ok<List<ServiceResponse>>> ListAsync(BillingDbContext db, CancellationToken cancellationToken, bool includeArchived = false)
    {
        var services = await db.Services.AsNoTracking()
            .Where(s => includeArchived || s.IsActive)
            .OrderByDescending(s => s.IsActive).ThenBy(s => s.Kind).ThenBy(s => s.Name)
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(services.Select(ServiceResponse.From).ToList());
    }

    private static async Task<Created<ServiceResponse>> CreateAsync(
        CreateServiceRequest request, ITenantContext tenant, BillingDbContext db, CancellationToken cancellationToken)
    {
        var service = Service.Create(tenant.GymId!.Value, request.Name, request.Kind, request.Description, request.RequiresApproval, request.DurationMinutes, request.RequiresBooking);
        db.Services.Add(service);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created($"/api/v1/gyms/{tenant.GymId}/services/{service.Id}", ServiceResponse.From(service));
    }

    private static async Task<Results<Ok<ServiceResponse>, ProblemHttpResult>> UpdateAsync(
        Guid id, UpdateServiceRequest request, BillingDbContext db, CancellationToken cancellationToken)
    {
        if (await db.Services.FirstOrDefaultAsync(s => s.Id == id, cancellationToken) is not { } service)
        {
            return BillingErrors.ServiceNotFound.ToProblem();
        }

        service.Change(request.Name, request.Description, request.RequiresApproval, request.DurationMinutes, request.RequiresBooking);
        if (request.IsActive == true)
        {
            service.Restore();
        }

        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(ServiceResponse.From(service));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> ArchiveAsync(
        Guid id, BillingDbContext db, ISchedulingApi scheduling, CancellationToken cancellationToken)
    {
        if (await db.Services.FirstOrDefaultAsync(s => s.Id == id, cancellationToken) is not { } service)
        {
            return BillingErrors.ServiceNotFound.ToProblem();
        }

        // An active offer without one of its services would sell something that no longer exists.
        if (await db.Plans.AnyAsync(p => p.IsActive && p.Entitlements.Any(e => e.ServiceId == id), cancellationToken))
        {
            return BillingErrors.ServiceInUse.ToProblem();
        }

        // A class type without its service couldn't say which allowance a booking spends (#120).
        if (await scheduling.IsServiceInUseAsync(id, cancellationToken))
        {
            return BillingErrors.ServiceInSchedule.ToProblem();
        }

        service.Archive();
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }
}
