using LiftArena.Billing.Domain;
using LiftArena.Billing.Persistence;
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

internal sealed record StarterTemplateResponse(IReadOnlyList<ServiceResponse> Services, IReadOnlyList<PlanResponse> Plans);

/// <summary>
/// "Typical gym" (#31, onboarding step 4): three services and four offers a new gym can start from instead of an
/// empty catalog. Names are in the gym's language; prices are suggestions in whole denars, all editable or archivable.
/// Only for a gym without services, so pressing it twice can't duplicate anything.
/// </summary>
internal static class StarterTemplateEndpoint
{
    public static void Map(RouteGroupBuilder gym) =>
        gym.MapPost("/catalog/starter-template", ApplyAsync).WithName("ApplyStarterTemplate").WithTags("Catalog")
            .WithSummary("Fill an empty catalog with the \"Typical gym\" services and offers")
            .RequirePermission(Permissions.CatalogManage).ProducesProblem(StatusCodes.Status409Conflict);

    private static async Task<Results<Ok<StarterTemplateResponse>, ProblemHttpResult>> ApplyAsync(
        ITenantContext tenant, BillingDbContext db, ITenancyApi tenancy, CancellationToken cancellationToken)
    {
        if (await db.Services.AnyAsync(cancellationToken))
        {
            return BillingErrors.CatalogNotEmpty.ToProblem();
        }

        var gymId = tenant.GymId!.Value;
        var gym = (await tenancy.GetGymByIdAsync(gymId, cancellationToken))!;
        var mk = gym.DefaultLanguage == "mk";
        var currency = gym.Currency.Trim();
        Money Price(long denars) => new(denars * 100, currency); // minor units
        string T(string macedonian, string english) => mk ? macedonian : english;

        var access = Service.Create(gymId, T("Влез во теретана", "Gym access"), ServiceKind.Access, null, false, null, false);
        var semi = Service.Create(gymId, T("Полуперсонален тренинг", "Semi-personal training"), ServiceKind.SemiPersonal,
            T("Тренер ве следи на подот за време на неговите часови.", "A trainer supervises you on the floor during their hours."), false, null, false);
        var personal = Service.Create(gymId, T("Персонален тренинг", "Personal training"), ServiceKind.Appointment, null, requiresApproval: true, 60, false);

        var unlimited = (Service s) => new EntitlementDetails(s.Id, AllowanceType.Unlimited, null, null);
        PlanDetails Offer(string name, long denars, BillingType type, int? validityDays, params EntitlementDetails[] entitlements) => new(
            name, null, Price(denars), type, type == BillingType.Recurring ? BillingInterval.Month : null, validityDays,
            LocationAccess.AllLocations, [], 0, type == BillingType.Recurring ? 30 : 0, Price(0), entitlements);

        Plan[] plans =
        [
            Plan.Create(gymId, Offer(T("Месечна", "Monthly"), 1_800, BillingType.Recurring, null, unlimited(access))),
            Plan.Create(gymId, Offer(T("Месечна со тренер", "Monthly with trainer"), 3_000, BillingType.Recurring, null, unlimited(access), unlimited(semi))),
            Plan.Create(gymId, Offer(T("Персонален тренинг – 12 термини", "PT 12 sessions"), 9_000, BillingType.OneTime, 30,
                new EntitlementDetails(personal.Id, AllowanceType.Total, 12, null))),
            Plan.Create(gymId, Offer(T("Дневен влез", "Day pass"), 300, BillingType.OneTime, 1, new EntitlementDetails(access.Id, AllowanceType.Total, 1, null))),
        ];

        db.Services.AddRange(access, semi, personal);
        db.Plans.AddRange(plans);
        await db.SaveChangesAsync(cancellationToken); // all or nothing

        var services = new Dictionary<Guid, Service> { [access.Id] = access, [semi.Id] = semi, [personal.Id] = personal };
        return TypedResults.Ok(new StarterTemplateResponse(
            [.. services.Values.Select(ServiceResponse.From)], [.. plans.Select(p => PlanResponse.From(p, services))]));
    }
}
