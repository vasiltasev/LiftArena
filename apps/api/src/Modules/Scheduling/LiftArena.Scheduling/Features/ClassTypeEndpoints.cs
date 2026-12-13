using System.Text.RegularExpressions;
using FluentValidation;
using LiftArena.Billing.Contracts;
using LiftArena.Scheduling.Domain;
using LiftArena.Scheduling.Persistence;
using LiftArena.SharedKernel.Authorization;
using LiftArena.SharedKernel.Storage;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.SharedKernel.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Scheduling.Features;

/// <param name="ImageUrl">Permanent public address of the picture, or null.</param>
internal sealed record ClassTypeResponse(
    Guid Id, string Name, string? Description, Guid ServiceId, string? ServiceName, string Color, Uri? ImageUrl,
    int DefaultDurationMinutes, int DefaultCapacity, int? DefaultMinParticipants, bool IsActive)
{
    public static ClassTypeResponse From(ClassType t, IReadOnlyDictionary<Guid, ServiceInfo> services, IFileStorage files) => new(
        t.Id, t.Name, t.Description, t.ServiceId, services.TryGetValue(t.ServiceId, out var svc) ? svc.Name : null, t.Color,
        t.ImageBlob is null ? null : files.PublicUrl(FileContainers.Branding, t.ImageBlob),
        t.DefaultDurationMinutes, t.DefaultCapacity, t.DefaultMinParticipants, t.IsActive);
}

/// <param name="IsActive">PUT only: true restores an archived class type.</param>
internal sealed record ClassTypeRequest(
    string Name, Guid ServiceId, string Color, int DefaultDurationMinutes, int DefaultCapacity, string? Description = null,
    int? DefaultMinParticipants = null, bool? IsActive = null)
{
    public ClassTypeSettings ToSettings() => new(Name, Description, ServiceId, Color, DefaultDurationMinutes, DefaultCapacity, DefaultMinParticipants);
}

internal sealed partial class ClassTypeRequestValidator : AbstractValidator<ClassTypeRequest>
{
    public ClassTypeRequestValidator()
    {
        RuleFor(r => r.Name).Must(n => !string.IsNullOrWhiteSpace(n)).WithErrorCode("common.required").MaximumLength(80).WithErrorCode("common.too_long");
        RuleFor(r => r.Description).MaximumLength(1000).WithErrorCode("common.too_long");
        RuleFor(r => r.Color).Must(c => c is not null && HexColor().IsMatch(c)).WithErrorCode(SchedulingErrors.ColorInvalid);
        RuleFor(r => r.DefaultDurationMinutes).InclusiveBetween(5, 480).WithErrorCode(SchedulingErrors.DurationInvalid);
        RuleFor(r => r.DefaultCapacity).InclusiveBetween(1, 500).WithErrorCode(SchedulingErrors.CapacityInvalid);
        RuleFor(r => r.DefaultMinParticipants)
            .Must((r, min) => min is null || (min >= 1 && min <= r.DefaultCapacity)).WithErrorCode(SchedulingErrors.MinParticipantsInvalid);
    }

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColor();
}

/// <summary>
/// Class types (#120): what classes the gym runs. Everyone at the gym reads them; Owners and Managers change them. Each
/// is tied to an active Class service. DELETE archives; PUT with <c>isActive: true</c> restores.
/// </summary>
internal static class ClassTypeEndpoints
{
    public static void Map(RouteGroupBuilder gym)
    {
        var types = gym.MapGroup("/class-types").WithTags("Scheduling");

        types.MapGet("/", ListAsync).WithName("GetClassTypes")
            .WithSummary("The gym's class types (archived ones too with ?includeArchived=true)").RequirePermission(Permissions.ScheduleRead);

        types.MapPost("/", CreateAsync).WithName("CreateClassType").WithSummary("Add a class type")
            .WithValidation<ClassTypeRequest>().RequirePermission(Permissions.ScheduleManage);

        types.MapPut("/{id:guid}", UpdateAsync).WithName("UpdateClassType").WithSummary("Change a class type")
            .WithValidation<ClassTypeRequest>().RequirePermission(Permissions.ScheduleManage)
            .ProducesProblem(StatusCodes.Status404NotFound);

        types.MapDelete("/{id:guid}", ArchiveAsync).WithName("ArchiveClassType").WithSummary("Archive a class type (kept for history)")
            .RequirePermission(Permissions.ScheduleManage)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<Ok<List<ClassTypeResponse>>> ListAsync(
        SchedulingDbContext db, IBillingApi billing, IFileStorage files, CancellationToken cancellationToken, bool includeArchived = false)
    {
        var types = await db.ClassTypes.AsNoTracking()
            .Where(t => includeArchived || t.IsActive)
            .OrderByDescending(t => t.IsActive).ThenBy(t => t.Name)
            .ToListAsync(cancellationToken);
        var services = await SpaceEndpoints.ServicesAsync(billing, cancellationToken);
        return TypedResults.Ok(types.Select(t => ClassTypeResponse.From(t, services, files)).ToList());
    }

    private static async Task<Results<Created<ClassTypeResponse>, ProblemHttpResult>> CreateAsync(
        ClassTypeRequest request, ITenantContext tenant, SchedulingDbContext db, IBillingApi billing, IFileStorage files, CancellationToken cancellationToken)
    {
        var services = await SpaceEndpoints.ServicesAsync(billing, cancellationToken);
        if (!IsClassService(services, request.ServiceId))
        {
            return ValidationProblems.Field("serviceId", SchedulingErrors.ServiceNotClass);
        }

        var type = ClassType.Create(tenant.GymId!.Value, request.ToSettings());
        db.ClassTypes.Add(type);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created($"/api/v1/gyms/{type.GymId}/class-types/{type.Id}", ClassTypeResponse.From(type, services, files));
    }

    private static async Task<Results<Ok<ClassTypeResponse>, ProblemHttpResult>> UpdateAsync(
        Guid id, ClassTypeRequest request, SchedulingDbContext db, IBillingApi billing, IFileStorage files, CancellationToken cancellationToken)
    {
        if (await db.ClassTypes.FirstOrDefaultAsync(t => t.Id == id, cancellationToken) is not { } type)
        {
            return SchedulingErrors.ClassTypeNotFound.ToProblem();
        }

        var services = await SpaceEndpoints.ServicesAsync(billing, cancellationToken);
        if (!IsClassService(services, request.ServiceId))
        {
            return ValidationProblems.Field("serviceId", SchedulingErrors.ServiceNotClass);
        }

        type.Change(request.ToSettings());
        if (request.IsActive == true)
        {
            type.Restore();
        }

        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(ClassTypeResponse.From(type, services, files));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> ArchiveAsync(Guid id, SchedulingDbContext db, CancellationToken cancellationToken)
    {
        if (await db.ClassTypes.FirstOrDefaultAsync(t => t.Id == id, cancellationToken) is not { } type)
        {
            return SchedulingErrors.ClassTypeNotFound.ToProblem();
        }

        type.Archive();
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static bool IsClassService(IReadOnlyDictionary<Guid, ServiceInfo> services, Guid serviceId) =>
        services.TryGetValue(serviceId, out var service) && service is { IsActive: true, Kind: "Class" };
}
