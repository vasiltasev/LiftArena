using FluentValidation;
using LiftArena.Billing.Domain;
using LiftArena.Billing.Persistence;
using LiftArena.SharedKernel.Auditing;
using LiftArena.SharedKernel.Authorization;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.SharedKernel.Web;
using LiftArena.Tenancy.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Billing.Features;

internal sealed record EntitlementDto(Guid ServiceId, AllowanceType AllowanceType, int? Quantity = null, AllowancePeriod? Period = null);

/// <summary>The whole offer (POST and PUT). Money in minor units of the gym's currency, e.g. 1,800 MKD = { "amount": 180000, "currency": "MKD" }.</summary>
internal sealed record PlanRequest(
    string Name,
    string? Description,
    Money Price,
    BillingType BillingType,
    BillingInterval? Interval,
    int? ValidityDays,
    LocationAccess LocationAccess,
    IReadOnlyList<Guid>? LocationIds,
    int MinimumCommitmentMonths,
    int MaxFreezeDaysPerYear,
    Money? JoiningFee,
    IReadOnlyList<EntitlementDto> Entitlements);

internal sealed record EntitlementResponse(
    Guid ServiceId, string ServiceName, ServiceKind ServiceKind, AllowanceType AllowanceType, int? Quantity, AllowancePeriod? Period);

/// <param name="Version">Send back as If-Match when saving (also in the ETag header).</param>
internal sealed record PlanResponse(
    Guid Id, string Name, string? Description, Money Price, BillingType BillingType, BillingInterval? Interval, int? ValidityDays,
    LocationAccess LocationAccess, IReadOnlyList<Guid> LocationIds, int MinimumCommitmentMonths, int MaxFreezeDaysPerYear, Money JoiningFee,
    IReadOnlyList<EntitlementResponse> Entitlements, bool IsActive, uint Version)
{
    public static PlanResponse From(Plan p, IReadOnlyDictionary<Guid, Service> services) => new(
        p.Id, p.Name, p.Description, p.Price, p.BillingType, p.Interval, p.ValidityDays, p.LocationAccess,
        [.. p.Locations.Select(l => l.LocationId)], p.MinimumCommitmentMonths, p.MaxFreezeDaysPerYear, p.JoiningFee,
        [.. p.Entitlements
            .Select(e => (Entitlement: e, Service: services.GetValueOrDefault(e.ServiceId)))
            .OrderBy(x => x.Service?.Kind).ThenBy(x => x.Service?.Name)
            .Select(x => new EntitlementResponse(x.Entitlement.ServiceId, x.Service?.Name ?? "", x.Service?.Kind ?? ServiceKind.Access, x.Entitlement.AllowanceType, x.Entitlement.Quantity, x.Entitlement.Period))],
        p.IsActive, p.Version);
}

/// <summary>Shape and combination rules. Whether the services and locations exist at this gym is checked by the handler.</summary>
internal sealed class PlanRequestValidator : AbstractValidator<PlanRequest>
{
    public const long MaxPrice = 100_000_000_00; // 100 million in minor units: catches typos, not real prices

    public PlanRequestValidator()
    {
        RuleFor(r => r.Name).Must(n => !string.IsNullOrWhiteSpace(n)).WithErrorCode("common.required").MaximumLength(100).WithErrorCode("common.too_long");
        RuleFor(r => r.Description).MaximumLength(1000).WithErrorCode("common.too_long");
        RuleFor(r => r.Price.Amount).InclusiveBetween(0, MaxPrice).WithErrorCode(BillingErrors.PriceInvalid).OverridePropertyName("price");
        RuleFor(r => r.JoiningFee!.Value.Amount).InclusiveBetween(0, MaxPrice).WithErrorCode(BillingErrors.PriceInvalid).OverridePropertyName("joiningFee")
            .When(r => r.JoiningFee is not null);
        RuleFor(r => r.BillingType).IsInEnum().WithErrorCode("common.bad_request");
        RuleFor(r => r.LocationAccess).IsInEnum().WithErrorCode("common.bad_request");

        // Recurring: renews every month or year; may have a commitment and freezes. One-time: valid N days.
        RuleFor(r => r.Interval).NotNull().WithErrorCode(BillingErrors.IntervalRequired).When(r => r.BillingType == BillingType.Recurring);
        RuleFor(r => r.ValidityDays).NotNull().WithErrorCode(BillingErrors.ValidityInvalid).When(r => r.BillingType == BillingType.OneTime);
        RuleFor(r => r.ValidityDays).InclusiveBetween(1, 730).WithErrorCode(BillingErrors.ValidityInvalid).When(r => r.BillingType == BillingType.OneTime && r.ValidityDays is not null);
        RuleFor(r => r.MinimumCommitmentMonths).InclusiveBetween(0, 36).WithErrorCode(BillingErrors.CommitmentInvalid);
        RuleFor(r => r.MaxFreezeDaysPerYear).InclusiveBetween(0, 365).WithErrorCode(BillingErrors.FreezeInvalid);

        RuleFor(r => r.LocationIds).NotEmpty().WithErrorCode(BillingErrors.LocationsRequired).When(r => r.LocationAccess == LocationAccess.SelectedLocations);

        RuleFor(r => r.Entitlements).NotEmpty().WithErrorCode(BillingErrors.EntitlementsRequired)
            .Must(e => e is null || e.Select(x => x.ServiceId).Distinct().Count() == e.Count).WithErrorCode(BillingErrors.EntitlementInvalid);
        RuleForEach(r => r.Entitlements).Must(IsValidAllowance).WithErrorCode(BillingErrors.EntitlementInvalid);
    }

    private static bool IsValidAllowance(EntitlementDto e) => e.AllowanceType switch
    {
        AllowanceType.Unlimited => true,
        AllowanceType.Total => e.Quantity is >= 1 and <= 1000,
        AllowanceType.PerPeriod => e.Quantity is >= 1 and <= 1000 && e.Period is not null && Enum.IsDefined(e.Period.Value),
        _ => false,
    };
}

/// <summary>
/// Offers (#31): what members buy, made of services with limits. Staff see them all (front desk sells them), Owners
/// and Managers build them. Editing uses ETags; archiving replaces deleting (purchases point to offers).
/// </summary>
internal static class PlanEndpoints
{
    public static void Map(RouteGroupBuilder gym)
    {
        var plans = gym.MapGroup("/plans").WithTags("Catalog");

        plans.MapGet("/", ListAsync).WithName("GetPlans").WithSummary("The gym's offers (archived ones too with ?includeArchived=true)")
            .RequirePermission(Permissions.CatalogRead);

        plans.MapGet("/{id:guid}", GetAsync).WithName("GetPlan").WithSummary("One offer (ETag)")
            .RequirePermission(Permissions.CatalogRead).ProducesProblem(StatusCodes.Status404NotFound);

        plans.MapPost("/", CreateAsync).WithName("CreatePlan").WithSummary("Create an offer")
            .WithValidation<PlanRequest>().RequirePermission(Permissions.CatalogManage);

        plans.MapPut("/{id:guid}", UpdateAsync).WithName("UpdatePlan").WithSummary("Replace an offer (If-Match required)")
            .WithValidation<PlanRequest>().RequirePermission(Permissions.CatalogManage)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status412PreconditionFailed).ProducesProblem(StatusCodes.Status428PreconditionRequired);

        plans.MapPost("/{id:guid}/archive", (Guid id, BillingDbContext db, IAuditLog audit, CancellationToken ct) => SetActiveAsync(id, false, db, audit, ct))
            .WithName("ArchivePlan").WithSummary("Stop selling an offer (existing members keep it)").RequirePermission(Permissions.CatalogManage);

        plans.MapPost("/{id:guid}/restore", (Guid id, BillingDbContext db, IAuditLog audit, CancellationToken ct) => SetActiveAsync(id, true, db, audit, ct))
            .WithName("RestorePlan").WithSummary("Sell an archived offer again").RequirePermission(Permissions.CatalogManage);
    }

    /// <summary>What the audit log keeps of an offer (#182): the terms members pay for, not its Stripe bookkeeping.</summary>
    private static object Snapshot(Plan plan) => new
    {
        name = plan.Name,
        price = plan.Price,
        joiningFee = plan.JoiningFee,
        billingType = plan.BillingType,
        interval = plan.Interval,
        validityDays = plan.ValidityDays,
        minimumCommitmentMonths = plan.MinimumCommitmentMonths,
        maxFreezeDaysPerYear = plan.MaxFreezeDaysPerYear,
        active = plan.IsActive,
    };

    private static IQueryable<Plan> WithChildren(BillingDbContext db) => db.Plans.Include(p => p.Entitlements).Include(p => p.Locations);

    private static async Task<Dictionary<Guid, Service>> ServicesAsync(BillingDbContext db, CancellationToken cancellationToken) =>
        await db.Services.AsNoTracking().ToDictionaryAsync(s => s.Id, cancellationToken);

    private static async Task<Ok<List<PlanResponse>>> ListAsync(BillingDbContext db, CancellationToken cancellationToken, bool includeArchived = false)
    {
        var plans = await WithChildren(db).AsNoTracking().Where(p => includeArchived || p.IsActive)
            .OrderByDescending(p => p.IsActive).ThenBy(p => p.Name).ToListAsync(cancellationToken);
        var services = await ServicesAsync(db, cancellationToken);
        return TypedResults.Ok(plans.Select(p => PlanResponse.From(p, services)).ToList());
    }

    private static async Task<Results<Ok<PlanResponse>, ProblemHttpResult>> GetAsync(Guid id, BillingDbContext db, HttpResponse response, CancellationToken cancellationToken)
    {
        if (await WithChildren(db).AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, cancellationToken) is not { } plan)
        {
            return BillingErrors.PlanNotFound.ToProblem();
        }

        ETags.Set(response, plan.Version);
        return TypedResults.Ok(PlanResponse.From(plan, await ServicesAsync(db, cancellationToken)));
    }

    private static async Task<Results<Created<PlanResponse>, ProblemHttpResult>> CreateAsync(
        PlanRequest request, ITenantContext tenant, BillingDbContext db, ITenancyApi tenancy, IAuditLog audit, CancellationToken cancellationToken)
    {
        var gymId = tenant.GymId!.Value;
        var services = await ServicesAsync(db, cancellationToken);
        if (await CheckReferencesAsync(request, gymId, services, tenancy, cancellationToken) is { } problem)
        {
            return problem;
        }

        var plan = Plan.Create(gymId, ToDetails(request));
        db.Plans.Add(plan);
        audit.Record(db, new AuditRecord(AuditActions.OfferCreated, nameof(Plan), plan.Id, After: Snapshot(plan)));
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created($"/api/v1/gyms/{gymId}/plans/{plan.Id}", PlanResponse.From(plan, services));
    }

    private static async Task<Results<Ok<PlanResponse>, ProblemHttpResult>> UpdateAsync(
        Guid id, PlanRequest request, ITenantContext tenant, BillingDbContext db, ITenancyApi tenancy, HttpRequest http, IAuditLog audit,
        CancellationToken cancellationToken)
    {
        if (!ETags.TryReadIfMatch(http, out var expected))
        {
            return ETags.Missing.ToProblem();
        }

        if (await WithChildren(db).FirstOrDefaultAsync(p => p.Id == id, cancellationToken) is not { } plan)
        {
            return BillingErrors.PlanNotFound.ToProblem();
        }

        if (plan.Version != expected)
        {
            return ETags.Stale.ToProblem();
        }

        var services = await ServicesAsync(db, cancellationToken);
        if (await CheckReferencesAsync(request, tenant.GymId!.Value, services, tenancy, cancellationToken) is { } problem)
        {
            return problem;
        }

        db.Entry(plan).Property(p => p.Version).OriginalValue = expected; // "WHERE xmin = expected" on save
        var before = Snapshot(plan);
        plan.Change(ToDetails(request));
        audit.Record(db, new AuditRecord(AuditActions.OfferChanged, nameof(Plan), plan.Id, Before: before, After: Snapshot(plan)));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ETags.Stale.ToProblem();
        }

        ETags.Set(http.HttpContext.Response, plan.Version);
        return TypedResults.Ok(PlanResponse.From(plan, services));
    }

    private static async Task<Results<Ok<PlanResponse>, ProblemHttpResult>> SetActiveAsync(
        Guid id, bool active, BillingDbContext db, IAuditLog audit, CancellationToken cancellationToken)
    {
        if (await WithChildren(db).FirstOrDefaultAsync(p => p.Id == id, cancellationToken) is not { } plan)
        {
            return BillingErrors.PlanNotFound.ToProblem();
        }

        var services = await ServicesAsync(db, cancellationToken);
        if (active && plan.Entitlements.Any(e => !services.TryGetValue(e.ServiceId, out var s) || !s.IsActive))
        {
            return ValidationProblems.Field("entitlements", BillingErrors.ServiceInvalid); // restore its archived services first
        }

        var before = Snapshot(plan);
        if (active)
        {
            plan.Restore();
        }
        else
        {
            plan.Archive();
        }

        audit.Record(db, new AuditRecord(AuditActions.OfferChanged, nameof(Plan), plan.Id, Before: before, After: Snapshot(plan)));
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(PlanResponse.From(plan, services));
    }

    /// <summary>The gym's currency, its active services, its open locations: things only the database knows.</summary>
    private static async Task<ProblemHttpResult?> CheckReferencesAsync(
        PlanRequest request, Guid gymId, IReadOnlyDictionary<Guid, Service> services, ITenancyApi tenancy, CancellationToken cancellationToken)
    {
        var gym = await tenancy.GetGymByIdAsync(gymId, cancellationToken);
        var currency = gym?.Currency.Trim();
        if (request.Price.Currency != currency || (request.JoiningFee is { } fee && fee.Currency != currency))
        {
            return ValidationProblems.Field("price", BillingErrors.CurrencyInvalid);
        }

        if (request.Entitlements.Any(e => !services.TryGetValue(e.ServiceId, out var s) || !s.IsActive))
        {
            return ValidationProblems.Field("entitlements", BillingErrors.ServiceInvalid);
        }

        if (request.LocationAccess == LocationAccess.SelectedLocations)
        {
            var open = await tenancy.GetActiveLocationIdsAsync(gymId, cancellationToken);
            if (request.LocationIds!.Any(id => !open.Contains(id)))
            {
                return ValidationProblems.Field("locationIds", BillingErrors.LocationInvalid);
            }
        }

        return null;
    }

    private static PlanDetails ToDetails(PlanRequest r) => new(
        r.Name, r.Description, r.Price, r.BillingType, r.Interval, r.ValidityDays, r.LocationAccess, r.LocationIds ?? [],
        r.MinimumCommitmentMonths, r.MaxFreezeDaysPerYear, r.JoiningFee ?? Money.Zero(r.Price.Currency),
        [.. r.Entitlements.Select(e => new EntitlementDetails(e.ServiceId, e.AllowanceType, e.Quantity, e.Period))]);

}
