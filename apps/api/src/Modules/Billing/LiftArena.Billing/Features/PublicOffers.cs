using LiftArena.Billing.Domain;
using LiftArena.Billing.Persistence;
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

/// <summary>What a visitor sees of an offer: no version, no archived offers, nothing internal.</summary>
internal sealed record PublicOfferResponse(
    Guid Id, string Name, string? Description, Money Price, BillingType BillingType, BillingInterval? Interval, int? ValidityDays,
    LocationAccess LocationAccess, IReadOnlyList<Guid> LocationIds, int MinimumCommitmentMonths, Money JoiningFee,
    IReadOnlyList<EntitlementResponse> Entitlements);

/// <summary>
/// The offers on a gym's public page and in the app's gym preview (#27, #28): active offers of a gym whose page is
/// public. Anyone may read them. The gym is found by its address, then selected, because offers are tenant data (RLS).
/// </summary>
internal static class PublicOffersEndpoint
{
    public static void Map(RouteGroupBuilder publicGroup) =>
        publicGroup.MapGet("/gyms/{slug}/offers", GetAsync).WithName("GetPublicOffers").WithSummary("A public gym's offers")
            .ProducesProblem(StatusCodes.Status404NotFound);

    private static async Task<Results<Ok<List<PublicOfferResponse>>, ProblemHttpResult>> GetAsync(
        string slug, ITenancyApi tenancy, TenantContext tenant, BillingDbContext db, CancellationToken cancellationToken)
    {
        if (await tenancy.GetPublicGymIdAsync(slug, cancellationToken) is not { } gymId)
        {
            return Error.NotFound("tenancy.gym_not_found", "No public gym with this address.").ToProblem();
        }

        tenant.SelectGym(gymId);
        var plans = await db.Plans.AsNoTracking().Include(p => p.Entitlements).Include(p => p.Locations)
            .Where(p => p.IsActive).OrderBy(p => p.Price.Amount).ToListAsync(cancellationToken);
        var services = await db.Services.AsNoTracking().ToDictionaryAsync(s => s.Id, cancellationToken);

        return TypedResults.Ok(plans.Select(p => PlanResponse.From(p, services)).Select(p => new PublicOfferResponse(
            p.Id, p.Name, p.Description, p.Price, p.BillingType, p.Interval, p.ValidityDays, p.LocationAccess, p.LocationIds,
            p.MinimumCommitmentMonths, p.JoiningFee, p.Entitlements)).ToList());
    }
}
