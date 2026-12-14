using FluentValidation;
using LiftArena.Billing.Contracts;
using LiftArena.Billing.Domain;
using LiftArena.Billing.Features;
using LiftArena.Billing.Payments;
using LiftArena.Billing.Payments.Stripe;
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
        services.AddSingleton<IPaymentProvider, ManualPaymentProvider>(); // card purchases join in #35
        services.AddOptions<StripeOptions>().BindConfiguration(StripeOptions.Section);
        services.AddOptions<BillingWebOptions>().BindConfiguration("Auth"); // shares Auth:WebBaseUrl with Identity
        services.AddScoped<IStripeGateway, StripeGateway>(); // resolved only when Stripe is configured
        services.AddExceptionHandler<StripeExceptionHandler>();
        services.AddScoped<IInboxHandler, AccountUpdatedHandler>();
        services.AddScoped<CardPaymentRecorder>();
        services.AddScoped<IInboxHandler, InvoicePaidHandler>();
        services.AddScoped<IInboxHandler, PaymentIntentSucceededHandler>();
        services.AddScoped<SubscriptionPlans>();
        services.AddScoped<IPlatformStripeGateway, PlatformStripeGateway>(); // resolved only when Stripe is configured
        services.AddScoped<PlatformSubscriptions>();
        services.AddScoped<IInboxHandler, CheckoutCompletedHandler>();
        services.AddScoped<IInboxHandler, PlatformSubscriptionChangedHandler>();
        services.AddScoped<IInboxHandler, InvoicePaymentFailedHandler>();
        services.AddScoped<IInboxHandler, SubscriptionDeletedHandler>();
        services.AddScoped<IInboxHandler, SetupIntentSucceededHandler>();
        services.AddDomainEventHandler<PaymentsRecorded, SendReceiptEmail>();
        services.AddDomainEventHandler<Scheduling.Contracts.AppointmentConfirmed, Features.AssignPersonalClient>();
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
        PlanLifecycleEndpoints.Map(groups.Gym);
        TrainerEndpoints.Map(groups.Gym);
        MyMembersEndpoints.Map(groups.Gym);
        TrainerChangeEndpoints.Map(groups.Gym);
        PlatformBillingEndpoints.Map(groups);
        PaymentsListEndpoint.Map(groups.Gym);
        PaymentAccountEndpoints.Map(groups.Gym);
        CardPurchaseEndpoints.Map(groups.Gym);
        PromoCodeEndpoints.Map(groups.Gym);
        StripeWebhookEndpoint.Map(groups.Webhooks);
        return groups;
    }
}
