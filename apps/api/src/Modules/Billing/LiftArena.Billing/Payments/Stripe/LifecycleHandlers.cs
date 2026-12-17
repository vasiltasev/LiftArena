using LiftArena.Billing.Domain;
using LiftArena.Billing.Payments;
using LiftArena.Billing.Persistence;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Stripe;

namespace LiftArena.Billing.Payments.Stripe;

/// <summary>
/// Finds the member plan a Stripe subscription belongs to (#36): the metadata LiftArena put on the subscription names the
/// gym, which is selected first so row-level security applies, and the plan must be linked to that same subscription.
/// </summary>
internal sealed class SubscriptionPlans(TenantContext tenant, BillingDbContext db)
{
    public async Task<MemberPlan?> FindAsync(IReadOnlyDictionary<string, string> metadata, string subscriptionRef, CancellationToken cancellationToken)
    {
        if (!metadata.TryGetValue(StripeMetadata.GymId, out var gymText) || !Guid.TryParse(gymText, out var gymId))
        {
            return null; // not created by LiftArena
        }

        tenant.SelectGym(gymId);
        return await db.MemberPlans.FirstOrDefaultAsync(m => m.StripeSubscriptionRef == subscriptionRef, cancellationToken);
    }
}

/// <summary>
/// invoice.payment_failed: a renewal couldn't be charged. The plan becomes PastDue; CanUse lets the member in during the
/// gym's grace period while Stripe retries. A first payment that fails is left to the Payment Sheet (the plan stays
/// Incomplete).
/// </summary>
internal sealed class InvoicePaymentFailedHandler(IStripeGateway gateway, SubscriptionPlans plans, BillingDbContext db, PlatformSubscriptions platform, TimeProvider clock) : IInboxHandler
{
    public string Source => StripeWebhookEndpoint.Source;

    public bool Handles(string type) => type == EventTypes.InvoicePaymentFailed;

    public async Task HandleAsync(InboxMessage message, CancellationToken cancellationToken)
    {
        var stripeEvent = EventUtility.ParseEvent(message.Payload, throwOnApiVersionMismatch: false);
        if (stripeEvent.Account is null && PlatformEvents.SubscriptionOf(stripeEvent) is { } platformSubscription)
        {
            await platform.SyncAsync(platformSubscription, cancellationToken); // a gym paying LiftArena (#38)
            return;
        }

        if (stripeEvent.Account is not { } accountRef || stripeEvent.Data.Object is not IHasId { Id: { } invoiceRef })
        {
            return;
        }

        var invoice = await gateway.GetInvoiceAsync(accountRef, invoiceRef, cancellationToken);
        if (invoice.IsPaid || invoice.SubscriptionRef is null)
        {
            return; // paid in the meantime (events can arrive late)
        }

        var memberPlan = await plans.FindAsync(invoice.Metadata, invoice.SubscriptionRef, cancellationToken);
        if (memberPlan is null || memberPlan.Status is not (MemberPlanStatus.Active or MemberPlanStatus.PastDue))
        {
            return;
        }

        var planName = await db.Plans.Where(p => p.Id == memberPlan.PlanId).Select(p => p.Name).SingleAsync(cancellationToken);
        memberPlan.MarkPastDue(clock.GetUtcNow(), planName); // the grace period counts from the first failure
        await db.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>
/// customer.subscription.deleted: the subscription ended, either at the end of the period after a cancellation or because
/// every retry of a failed payment failed. Either way the plan is Cancelled.
/// </summary>
internal sealed class SubscriptionDeletedHandler(IStripeGateway gateway, SubscriptionPlans plans, BillingDbContext db, PlatformSubscriptions platform, TimeProvider clock) : IInboxHandler
{
    public string Source => StripeWebhookEndpoint.Source;

    public bool Handles(string type) => type == EventTypes.CustomerSubscriptionDeleted;

    public async Task HandleAsync(InboxMessage message, CancellationToken cancellationToken)
    {
        var stripeEvent = EventUtility.ParseEvent(message.Payload, throwOnApiVersionMismatch: false);
        if (stripeEvent.Account is null && PlatformEvents.SubscriptionOf(stripeEvent) is { } platformSubscription)
        {
            await platform.SyncAsync(platformSubscription, cancellationToken); // a gym's LiftArena plan ended (#38)
            return;
        }

        if (stripeEvent.Account is not { } accountRef || stripeEvent.Data.Object is not IHasId { Id: { } subscriptionRef })
        {
            return;
        }

        var subscription = await gateway.GetSubscriptionAsync(accountRef, subscriptionRef, cancellationToken);
        if (subscription.Status != "canceled")
        {
            return;
        }

        var memberPlan = await plans.FindAsync(subscription.Metadata, subscription.SubscriptionRef, cancellationToken);
        if (memberPlan is null || memberPlan.Status is MemberPlanStatus.Cancelled or MemberPlanStatus.Incomplete)
        {
            return; // already done, or a checkout that was never paid
        }

        var now = clock.GetUtcNow();
        memberPlan.Cancel(now, memberPlan.Status == MemberPlanStatus.PastDue ? "Payment failed" : null);
        await Features.TrainerChangeEndpoints.DropPendingAsync(db, memberPlan.Id, now, cancellationToken); // not renewed: no new trainer (#130)
        foreach (var assignment in await db.TrainerAssignments.Where(a => a.MemberPlanId == memberPlan.Id && (a.EndsAt == null || a.EndsAt > now) && a.StartsAt <= now).ToListAsync(cancellationToken))
        {
            assignment.End(now); // the trainer's place frees up (#37)
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>
/// setup_intent.succeeded: the member saved a new card (POST /me/payment-method). It becomes the default of their card
/// subscriptions at this gym, and an overdue invoice is retried with it straight away.
/// </summary>
internal sealed class SetupIntentSucceededHandler(IStripeGateway gateway, TenantContext tenant, BillingDbContext db, TimeProvider clock) : IInboxHandler
{
    public string Source => StripeWebhookEndpoint.Source;

    public bool Handles(string type) => type == EventTypes.SetupIntentSucceeded;

    public async Task HandleAsync(InboxMessage message, CancellationToken cancellationToken)
    {
        var stripeEvent = EventUtility.ParseEvent(message.Payload, throwOnApiVersionMismatch: false);
        if (stripeEvent.Account is not { } accountRef || stripeEvent.Data.Object is not IHasId { Id: { } setupRef })
        {
            return;
        }

        var card = await gateway.GetSetupIntentAsync(accountRef, setupRef, cancellationToken);
        if (!card.Succeeded || card.CustomerRef is null || card.PaymentMethodRef is null
            || !card.Metadata.TryGetValue(StripeMetadata.GymId, out var gymText) || !Guid.TryParse(gymText, out var gymId)
            || !card.Metadata.TryGetValue(StripeMetadata.GymUserId, out var memberText) || !Guid.TryParse(memberText, out var gymUserId))
        {
            return;
        }

        tenant.SelectGym(gymId);
        var customer = await db.StripeCustomers.FirstOrDefaultAsync(c => c.GymUserId == gymUserId, cancellationToken);
        if (customer?.CustomerRef != card.CustomerRef)
        {
            return; // the card was saved for someone else's customer: ignore
        }

        var now = clock.GetUtcNow();
        var subscriptionRefs = await db.MemberPlans
            .Where(m => m.GymUserId == gymUserId && m.StripeSubscriptionRef != null && m.Status != MemberPlanStatus.Incomplete
                && m.Status != MemberPlanStatus.Cancelled && m.Status != MemberPlanStatus.Expired && m.CurrentPeriodEnd > now)
            .Select(m => m.StripeSubscriptionRef!).ToListAsync(cancellationToken);
        await gateway.UseCardAsync(accountRef, card.CustomerRef, card.PaymentMethodRef, subscriptionRefs, cancellationToken);
    }
}
