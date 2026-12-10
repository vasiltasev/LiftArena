using FluentValidation;
using LiftArena.Billing.Domain;
using LiftArena.Billing.Persistence;
using LiftArena.SharedKernel.Authorization;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.SharedKernel.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LiftArena.Billing.Features;

/// <param name="AmountOff">In the gym's currency, minor units; give either this or PercentOff.</param>
internal sealed record CreatePromoCodeRequest(
    string Code, int? PercentOff, Money? AmountOff, PromoDuration Duration, int? DurationMonths, int? MaxRedemptions, DateTimeOffset? ExpiresAt, IReadOnlyList<Guid> PlanIds);

internal sealed record UpdatePromoCodeRequest(bool IsActive);

internal sealed record PromoCodeResponse(
    Guid Id, string Code, int? PercentOff, Money? AmountOff, PromoDuration Duration, int? DurationMonths, int? MaxRedemptions, DateTimeOffset? ExpiresAt,
    bool IsActive, IReadOnlyList<Guid> PlanIds, int TimesUsed);

internal sealed class CreatePromoCodeValidator : AbstractValidator<CreatePromoCodeRequest>
{
    public CreatePromoCodeValidator()
    {
        RuleFor(r => r.Code).Must(c => PromoCode.IsValidCode(PromoCode.Normalize(c ?? string.Empty))).WithErrorCode("billing.promo_code_format");
        RuleFor(r => r).Must(r => (r.PercentOff is null) != (r.AmountOff is null)).WithName("percentOff").WithErrorCode("billing.promo_discount_required");
        RuleFor(r => r.PercentOff).InclusiveBetween(1, 99).When(r => r.PercentOff is not null).WithErrorCode("billing.promo_percent_range");
        RuleFor(r => r.AmountOff!.Value.Amount).GreaterThan(0).When(r => r.AmountOff is not null).WithName("amountOff").WithErrorCode("billing.promo_amount_invalid");
        RuleFor(r => r.DurationMonths).InclusiveBetween(1, 36).When(r => r.Duration == PromoDuration.Repeating).WithErrorCode("billing.promo_months_range");
        RuleFor(r => r.MaxRedemptions).GreaterThan(0).When(r => r.MaxRedemptions is not null).WithErrorCode("billing.promo_limit_invalid");
        RuleFor(r => r.PlanIds).NotEmpty().WithErrorCode("billing.promo_offers_required");
    }
}

/// <summary>
/// Promo codes in the catalog (#35): Owners and Managers create them for chosen offers and switch them off; codes are
/// never deleted (members' purchases point to them). How often each was used comes from the paid purchases.
/// </summary>
internal static class PromoCodeEndpoints
{
    public static void Map(RouteGroupBuilder gym)
    {
        gym.MapGet("/promo-codes", ListAsync).WithName("ListPromoCodes").WithTags("Catalog")
            .WithSummary("The gym's promo codes with how often each was used").RequirePermission(Permissions.CatalogManage);
        gym.MapPost("/promo-codes", CreateAsync).WithName("CreatePromoCode").WithTags("Catalog")
            .WithSummary("Create a promo code for chosen offers").RequirePermission(Permissions.CatalogManage)
            .WithValidation<CreatePromoCodeRequest>().ProducesProblem(StatusCodes.Status409Conflict);
        gym.MapPatch("/promo-codes/{id:guid}", UpdateAsync).WithName("UpdatePromoCode").WithTags("Catalog")
            .WithSummary("Switch a promo code off or on").RequirePermission(Permissions.CatalogManage).ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<Ok<IReadOnlyList<PromoCodeResponse>>> ListAsync(BillingDbContext db, CancellationToken cancellationToken)
    {
        var promos = await db.PromoCodes.AsNoTracking().Include(p => p.Plans).OrderBy(p => p.Code).ToListAsync(cancellationToken);
        var used = await db.MemberPlans.Where(m => m.PromoCodeId != null && m.Status != MemberPlanStatus.Incomplete)
            .GroupBy(m => m.PromoCodeId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
        return TypedResults.Ok<IReadOnlyList<PromoCodeResponse>>([.. promos.Select(p => Response(p, used.GetValueOrDefault(p.Id)))]);
    }

    private static async Task<Results<Created<PromoCodeResponse>, ProblemHttpResult>> CreateAsync(
        CreatePromoCodeRequest request, ITenantContext tenant, BillingDbContext db, CancellationToken cancellationToken)
    {
        var known = await db.Plans.Where(p => request.PlanIds.Contains(p.Id)).Select(p => p.Id).ToListAsync(cancellationToken);
        if (known.Count != request.PlanIds.Distinct().Count())
        {
            return ValidationProblems.Field("planIds", BillingErrors.PlanNotFound.Code);
        }

        var gym = tenant.GymId!.Value;
        var promo = PromoCode.Create(gym, request.Code, request.PercentOff, request.AmountOff, request.Duration, request.DurationMonths, request.MaxRedemptions, request.ExpiresAt, known);
        db.PromoCodes.Add(promo);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return BillingErrors.PromoCodeTaken.ToProblem();
        }

        return TypedResults.Created($"/api/v1/gyms/{gym}/promo-codes/{promo.Id}", Response(promo, 0));
    }

    private static async Task<Results<Ok<PromoCodeResponse>, ProblemHttpResult>> UpdateAsync(
        Guid id, UpdatePromoCodeRequest request, BillingDbContext db, CancellationToken cancellationToken)
    {
        if (await db.PromoCodes.Include(p => p.Plans).FirstOrDefaultAsync(p => p.Id == id, cancellationToken) is not { } promo)
        {
            return BillingErrors.PromoCodeNotFound.ToProblem();
        }

        promo.SetActive(request.IsActive);
        await db.SaveChangesAsync(cancellationToken);
        var used = await db.MemberPlans.CountAsync(m => m.PromoCodeId == id && m.Status != MemberPlanStatus.Incomplete, cancellationToken);
        return TypedResults.Ok(Response(promo, used));
    }

    private static PromoCodeResponse Response(PromoCode p, int used) =>
        new(p.Id, p.Code, p.PercentOff, p.IsPercent ? null : p.AmountOff, p.Duration, p.DurationMonths, p.MaxRedemptions, p.ExpiresAt, p.IsActive, [.. p.Plans.Select(x => x.PlanId)], used);
}
