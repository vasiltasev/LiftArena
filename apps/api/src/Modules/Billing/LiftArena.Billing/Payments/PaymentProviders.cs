using LiftArena.Billing.Domain;
using LiftArena.SharedKernel.Domain;

namespace LiftArena.Billing.Payments;

/// <summary>What is being paid for, provider-neutral.</summary>
internal sealed record PaymentRequest(Guid GymId, Guid GymUserId, Guid MemberPlanId, Money Amount, PaymentMethod Method, string Description);

/// <param name="Completed">Paid now (cash, bank transfer). False = the member still has to pay (card: Stripe's Payment Sheet).</param>
/// <param name="ClientSecret">For the app's payment sheet when not completed (Stripe, #35).</param>
internal sealed record PaymentOutcome(bool Completed, string? ProviderReference = null, string? ClientSecret = null);

/// <summary>
/// Ports and adapters for money (ADR 0005): the rest of Billing doesn't know whether a payment is cash at the desk or a
/// card through Stripe. <see cref="ManualPaymentProvider"/> now; Stripe (#34, #35) and possibly cPay later. A card
/// payment is never treated as paid because the app says so: only the provider's webhook completes it.
/// </summary>
internal interface IPaymentProvider
{
    PaymentProviderKind Kind { get; }

    bool Handles(PaymentMethod method);

    Task<PaymentOutcome> CollectAsync(PaymentRequest request, CancellationToken cancellationToken);
}

/// <summary>Cash or bank transfer taken by a staff member: complete the moment it is recorded.</summary>
internal sealed class ManualPaymentProvider : IPaymentProvider
{
    public PaymentProviderKind Kind => PaymentProviderKind.Manual;

    public bool Handles(PaymentMethod method) => method is PaymentMethod.Cash or PaymentMethod.BankTransfer;

    public Task<PaymentOutcome> CollectAsync(PaymentRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(new PaymentOutcome(Completed: true));
}
