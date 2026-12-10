using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Billing.Domain;

internal enum PaymentKind
{
    Plan,
    JoiningFee,

    /// <summary>A point-of-sale sale (Phase 4, #51).</summary>
    Sale,
}

internal enum PaymentMethod
{
    /// <summary>Paid by card through Stripe (#35).</summary>
    Card,

    Cash,
    BankTransfer,

    /// <summary>A saved card charged off-session (POS, Phase 4).</summary>
    CardOnFile,
}

internal enum PaymentStatus
{
    Succeeded,
    Failed,
    Refunded,
    PartiallyRefunded,
}

/// <summary>
/// Money received (#33): one row per amount (an offer's price and its joining fee are two rows of one sale). Manual
/// payments record who took them. Card payments (#35) add Stripe's references (named *_ref: *_id columns must be uuids)
/// and are only written from Stripe's webhook.
/// </summary>
internal sealed class Payment : Entity, ITenantScoped
{
    private Payment(Guid gymId, Guid gymUserId, string description)
    {
        GymId = gymId;
        GymUserId = gymUserId;
        Description = description;
    }

    public Guid GymId { get; private set; }

    public Guid GymUserId { get; private set; }

    public Guid? MemberPlanId { get; private set; }

    /// <summary>Payments taken together share it (one receipt): e.g. the price and the joining fee of one sale.</summary>
    public Guid ReceiptId { get; private set; }

    public Money Amount { get; private set; }

    public PaymentKind Kind { get; private set; }

    public PaymentMethod Method { get; private set; }

    public PaymentStatus Status { get; private set; }

    public Money RefundedAmount { get; private set; }

    /// <summary>The staff member who took a cash or bank transfer payment.</summary>
    public Guid? RecordedByGymUserId { get; private set; }

    /// <summary>What it was for, as shown on the receipt (the offer's name at the time).</summary>
    public string Description { get; private set; }

    public DateTimeOffset PaidAt { get; private set; }

    /// <summary>Card payments: the Stripe invoice (subscriptions) or payment intent (one-time) it came from.</summary>
    public string? StripeInvoiceRef { get; private set; }

    public string? StripePaymentIntentRef { get; private set; }

    /// <summary>What can still be refunded.</summary>
    public Money Refundable => Amount - RefundedAmount;

    public bool CanRefund => Status is (PaymentStatus.Succeeded or PaymentStatus.PartiallyRefunded) && Refundable.Amount > 0;

    public void Refund(Money amount)
    {
        RefundedAmount += amount;
        Status = RefundedAmount == Amount ? PaymentStatus.Refunded : PaymentStatus.PartiallyRefunded;
    }

    public static Payment Manual(
        Guid gymId, Guid gymUserId, Guid memberPlanId, Guid receiptId, Money amount, PaymentKind kind, PaymentMethod method, Guid recordedBy, string description, DateTimeOffset at) =>
        new(gymId, gymUserId, description)
        {
            MemberPlanId = memberPlanId,
            ReceiptId = receiptId,
            Amount = amount,
            Kind = kind,
            Method = method,
            Status = PaymentStatus.Succeeded,
            RefundedAmount = Money.Zero(amount.Currency),
            RecordedByGymUserId = recordedBy,
            PaidAt = at,
        };

    internal static Payment ForCard(
        Guid gymId, Guid gymUserId, Guid memberPlanId, Guid receiptId, Money amount, PaymentKind kind, string description, DateTimeOffset at,
        string? invoiceRef, string? paymentIntentRef) =>
        new(gymId, gymUserId, description)
        {
            MemberPlanId = memberPlanId,
            ReceiptId = receiptId,
            Amount = amount,
            Kind = kind,
            Method = PaymentMethod.Card,
            Status = PaymentStatus.Succeeded,
            RefundedAmount = Money.Zero(amount.Currency),
            PaidAt = at,
            StripeInvoiceRef = invoiceRef,
            StripePaymentIntentRef = paymentIntentRef,
        };
}

internal static class CardPayment
{
    /// <summary>A card payment confirmed by Stripe's webhook (#35): never created from what an app says.</summary>
    public static Payment Create(
        Guid gymId, Guid gymUserId, Guid memberPlanId, Guid receiptId, Money amount, PaymentKind kind, string description, DateTimeOffset at,
        string? invoiceRef, string? paymentIntentRef) =>
        Payment.ForCard(gymId, gymUserId, memberPlanId, receiptId, amount, kind, description, at, invoiceRef, paymentIntentRef);
}

/// <summary>Internal: Billing's own handler emails the receipt (one per sale or renewal).</summary>
[EventName("billing.payments_recorded")]
internal sealed record PaymentsRecorded(Guid ReceiptId, Guid GymUserId, DateTimeOffset OccurredAt) : IDomainEvent;
