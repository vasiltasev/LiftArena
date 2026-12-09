using FluentValidation;
using LiftArena.Billing.Contracts;
using LiftArena.Billing.Features;
using LiftArena.Billing.Persistence;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Web;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.Billing;

/// <summary>The Billing module's only public entry points (catalog and offers now; member plans and payments later).</summary>
public static class BillingModule
{
    public static IServiceCollection AddBillingModule(this IServiceCollection services)
    {
        services.AddModuleDbContext<BillingDbContext>(BillingDbContext.SchemaName);
        services.AddScoped<IBillingApi, BillingApi>();
        services.AddValidatorsFromAssembly(typeof(BillingModule).Assembly, includeInternalTypes: true);
        return services;
    }

    public static ApiGroups MapBillingEndpoints(this ApiGroups groups)
    {
        ArgumentNullException.ThrowIfNull(groups);
        ServiceEndpoints.Map(groups.Gym);
        PlanEndpoints.Map(groups.Gym);
        StarterTemplateEndpoint.Map(groups.Gym);
        PublicOffersEndpoint.Map(groups.Public);
        MemberPlanEndpoints.Map(groups.Gym);
        return groups;
    }
}
