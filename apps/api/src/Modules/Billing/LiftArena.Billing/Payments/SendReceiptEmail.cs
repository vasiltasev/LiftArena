using LiftArena.Billing.Domain;
using LiftArena.Billing.Persistence;
using LiftArena.Identity.Contracts;
using LiftArena.Notifications.Contracts;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Messaging;
using LiftArena.Tenancy.Contracts;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Billing.Payments;

/// <summary>
/// Outbox handler: one receipt email per sale or renewal (#33), with the gym's branding, in the member's language. Sent
/// after the payment is saved, never inside the request (ADR 0004); a redelivered event sends it once (dedupe key).
/// </summary>
internal sealed class SendReceiptEmail(BillingDbContext db, ITenancyApi tenancy, IIdentityApi identity, IEmailService emails)
    : IDomainEventHandler<PaymentsRecorded>
{
    public async Task HandleAsync(PaymentsRecorded domainEvent, CancellationToken cancellationToken)
    {
        var payments = await db.Payments.AsNoTracking().Where(p => p.ReceiptId == domainEvent.ReceiptId).OrderBy(p => p.Kind).ToListAsync(cancellationToken);
        if (payments.Count == 0)
        {
            return;
        }

        var gymId = payments[0].GymId;
        var gym = await tenancy.GetGymByIdAsync(gymId, cancellationToken);
        var member = await tenancy.GetGymUserAsync(gymId, domainEvent.GymUserId, cancellationToken);
        var contact = member is null ? null : await identity.GetContactAsync(member.UserId, cancellationToken);
        if (gym is null || contact is null)
        {
            return; // the account was deleted in the meantime: nobody to send to
        }

        var total = payments.Aggregate(Money.Zero(payments[0].Amount.Currency), (sum, p) => sum + p.Amount);
        var method = payments[0].Method switch
        {
            PaymentMethod.Cash => ReceiptPaymentMethod.Cash,
            PaymentMethod.BankTransfer => ReceiptPaymentMethod.BankTransfer,
            _ => ReceiptPaymentMethod.Card,
        };
        var content = new ReceiptContent(
            $"{domainEvent.ReceiptId:N}"[..8].ToUpperInvariant(), payments[0].PaidAt,
            [.. payments.Select(p => new ReceiptLine(p.Description, 1, p.Amount))], total, method);

        await emails.SendAsync(
            new EmailRequest(
                contact.Email, contact.FirstName, contact.PreferredLanguage, gymId, content,
                DedupeKey: $"billing.receipt:{domainEvent.ReceiptId}", TimeZone: gym.DefaultTimeZone, RecipientUserId: contact.UserId),
            cancellationToken);
    }
}
