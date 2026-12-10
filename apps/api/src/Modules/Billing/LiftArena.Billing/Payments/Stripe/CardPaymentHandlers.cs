using LiftArena.Billing.Domain;
using LiftArena.Billing.Payments;
using LiftArena.Billing.Persistence;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Stripe;

namespace LiftArena.Billing.Payments.Stripe;

/// <summary>
/// Turns Stripe's word that money arrived into an active plan and a Payment (#35). Shared by both handlers:
/// <list type="bullet">
/// <item>the object is read back from Stripe with this SDK's API version (the webhook payload may be another version);</item>
/// <item>its metadata names the gym and the member plan, so the gym is selected first and row-level security applies;</item>
/// <item>each Stripe payment is recorded once (unique index on its reference), however often the event arrives.</item>
/// </list>
/// </summary>
internal sealed class CardPaymentRecorder(TenantContext tenant, BillingDbContext db, ITenancyApi tenancy, TimeProvider clock)
{
    public async Task RecordAsync(
        IReadOnlyDictionary<string, string> metadata, Money paid, string? invoiceRef, string? intentRef, string? subscriptionRef,
        DateTimeOffset? periodStart, DateTimeOffset? periodEnd, CancellationToken cancellationToken)
    {
        if (!metadata.TryGetValue(StripeMetadata.GymId, out var gymText) || !Guid.TryParse(gymText, out var gymId)
            || !metadata.TryGetValue(StripeMetadata.MemberPlanId, out var planText) || !Guid.TryParse(planText, out var memberPlanId))
        {
            return; // not created by LiftArena
        }

        tenant.SelectGym(gymId);
        var memberPlan = await db.MemberPlans.FirstOrDefaultAsync(m => m.Id == memberPlanId, cancellationToken);
        if (memberPlan is null || (subscriptionRef is not null && memberPlan.StripeSubscriptionRef != subscriptionRef))
        {
            return;
        }

        var already = invoiceRef is not null
            ? await db.Payments.AnyAsync(p => p.StripeInvoiceRef == invoiceRef, cancellationToken)
            : await db.Payments.AnyAsync(p => p.StripePaymentIntentRef == intentRef, cancellationToken);
        if (already)
        {
            return;
        }

        var plan = await db.Plans.SingleAsync(p => p.Id == memberPlan.PlanId, cancellationToken);
        var now = clock.GetUtcNow();
        var first = memberPlan.IsIncomplete;
        memberPlan.ActivateByCard(plan, periodStart ?? now, periodEnd);

        // The first payment carries the joining fee (if any): recorded as its own row, like at the desk.
        var receiptId = Guid.CreateVersion7();
        var fee = first ? memberPlan.FirstJoiningFee : Money.Zero(paid.Currency);
        List<Payment> payments = [CardPayment.Create(gymId, memberPlan.GymUserId, memberPlan.Id, receiptId, paid - fee, PaymentKind.Plan, plan.Name, now, invoiceRef, intentRef)];
        if (fee.Amount > 0)
        {
            var gym = await tenancy.GetGymByIdAsync(gymId, cancellationToken);
            var label = gym?.DefaultLanguage == "mk" ? "уписнина" : "joining fee";
            payments.Add(CardPayment.Create(gymId, memberPlan.GymUserId, memberPlan.Id, receiptId, fee, PaymentKind.JoiningFee, $"{plan.Name} · {label}", now, invoiceRef, intentRef));
        }

        memberPlan.Paid(receiptId, now); // the receipt email, through the outbox
        db.Payments.AddRange(payments);
        if (first && memberPlan.TrainerGymUserId is { } trainerId)
        {
            db.TrainerAssignments.Add(TrainerAssignment.SemiPersonal(memberPlan, trainerId)); // semi-personal (#37): starts once paid
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two deliveries of the same payment at once: the other one recorded it.
        }
    }
}

/// <summary>invoice.paid: a subscription's first payment (activates the plan) or a renewal (next period).</summary>
internal sealed class InvoicePaidHandler(IStripeGateway gateway, CardPaymentRecorder recorder, PlatformSubscriptions platform) : IInboxHandler
{
    public string Source => StripeWebhookEndpoint.Source;

    public bool Handles(string type) => type == EventTypes.InvoicePaid;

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
        // A zero invoice is the "trial" a freeze creates (#36): nothing was paid, and our dates already moved.
        if (!invoice.IsPaid || invoice.SubscriptionRef is null || invoice.AmountPaid == 0)
        {
            return;
        }

        await recorder.RecordAsync(
            invoice.Metadata, new Money(invoice.AmountPaid, invoice.Currency), invoice.InvoiceRef, null, invoice.SubscriptionRef,
            invoice.PeriodStart, invoice.PeriodEnd, cancellationToken);
    }
}

/// <summary>payment_intent.succeeded: a one-time offer paid by card. Subscription payments are handled by invoice.paid.</summary>
internal sealed class PaymentIntentSucceededHandler(IStripeGateway gateway, CardPaymentRecorder recorder) : IInboxHandler
{
    public string Source => StripeWebhookEndpoint.Source;

    public bool Handles(string type) => type == EventTypes.PaymentIntentSucceeded;

    public async Task HandleAsync(InboxMessage message, CancellationToken cancellationToken)
    {
        var stripeEvent = EventUtility.ParseEvent(message.Payload, throwOnApiVersionMismatch: false);
        if (stripeEvent.Account is not { } accountRef || stripeEvent.Data.Object is not IHasId { Id: { } intentRef })
        {
            return;
        }

        var intent = await gateway.GetPaymentIntentAsync(accountRef, intentRef, cancellationToken);
        if (!intent.Succeeded || !intent.Metadata.TryGetValue(StripeMetadata.Purchase, out var purchase) || purchase != "one_time")
        {
            return;
        }

        await recorder.RecordAsync(intent.Metadata, new Money(intent.Amount, intent.Currency), null, intent.IntentRef, null, null, null, cancellationToken);
    }
}
