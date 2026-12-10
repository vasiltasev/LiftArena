using LiftArena.SharedKernel.Messaging;
using Stripe;
using Stripe.Checkout;

namespace LiftArena.Billing.Payments.Stripe;

/// <summary>
/// Platform events (#38) come without an account (they happen on LiftArena's own Stripe account, not a gym's). These
/// handlers only find the subscription; <see cref="PlatformSubscriptions.SyncAsync"/> reads it back and writes it.
/// </summary>
internal static class PlatformEvents
{
    public static string? SubscriptionOf(Event stripeEvent) => stripeEvent.Data.Object switch
    {
        Subscription subscription => subscription.Id,
        Invoice invoice => invoice.Parent?.SubscriptionDetails?.SubscriptionId,
        _ => null,
    };
}

/// <summary>checkout.session.completed: the owner finished Stripe Checkout; the subscription it created is synced.</summary>
internal sealed class CheckoutCompletedHandler(IPlatformStripeGateway gateway, PlatformSubscriptions platform) : IInboxHandler
{
    public string Source => StripeWebhookEndpoint.Source;

    public bool Handles(string type) => type == EventTypes.CheckoutSessionCompleted;

    public async Task HandleAsync(InboxMessage message, CancellationToken cancellationToken)
    {
        var stripeEvent = EventUtility.ParseEvent(message.Payload, throwOnApiVersionMismatch: false);
        if (stripeEvent.Account is not null || stripeEvent.Data.Object is not IHasId { Id: { } sessionRef })
        {
            return; // gyms don't use Checkout on their own accounts
        }

        if (await gateway.GetCheckoutSubscriptionAsync(sessionRef, cancellationToken) is { } subscriptionRef)
        {
            await platform.SyncAsync(subscriptionRef, cancellationToken);
        }
    }
}

/// <summary>customer.subscription.created / updated on LiftArena's account: plan changes (billing portal), renewals, past due.</summary>
internal sealed class PlatformSubscriptionChangedHandler(PlatformSubscriptions platform) : IInboxHandler
{
    public string Source => StripeWebhookEndpoint.Source;

    public bool Handles(string type) => type is EventTypes.CustomerSubscriptionCreated or EventTypes.CustomerSubscriptionUpdated;

    public async Task HandleAsync(InboxMessage message, CancellationToken cancellationToken)
    {
        var stripeEvent = EventUtility.ParseEvent(message.Payload, throwOnApiVersionMismatch: false);
        if (stripeEvent.Account is null && PlatformEvents.SubscriptionOf(stripeEvent) is { } subscriptionRef)
        {
            await platform.SyncAsync(subscriptionRef, cancellationToken);
        }
    }
}
