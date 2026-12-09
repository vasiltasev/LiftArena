using FluentValidation;
using LiftArena.Billing.Contracts;
using LiftArena.Billing.Domain;
using LiftArena.Billing.Features;
using LiftArena.Billing.Payments;
using LiftArena.Billing.Persistence;
using LiftArena.SharedKernel.Messaging;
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
        services.AddSingleton<IPaymentProvider, ManualPaymentProvider>(); // Stripe joins in #34 / #35
        services.AddDomainEventHandler<PaymentsRecorded, SendReceiptEmail>();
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
        DeskSalesEndpoints.Map(groups.Gym);
        PaymentsListEndpoint.Map(groups.Gym);
        return groups;
    }
}
