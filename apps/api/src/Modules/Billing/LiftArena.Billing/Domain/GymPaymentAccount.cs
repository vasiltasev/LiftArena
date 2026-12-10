using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Billing.Domain;

internal enum PaymentAccountStatus
{
    NotConnected,

    /// <summary>Started, but Stripe still needs details from the gym (or hasn't finished checking them).</summary>
    DetailsNeeded,

    /// <summary>Card payments work.</summary>
    Ready,
}

/// <summary>
/// The gym's Stripe connected account (#34, ADR 0005): members pay the gym directly on it. The flags mirror Stripe and
/// are updated from the account.updated webhook (and on return from onboarding, in case the webhook is slow).
/// </summary>
internal sealed class GymPaymentAccount : Audited, ITenantScoped
{
    private GymPaymentAccount(Guid gymId, string stripeAccountRef)
    {
        GymId = gymId;
        StripeAccountRef = stripeAccountRef;
    }

    public Guid GymId { get; private set; }

    /// <summary>Stripe's account ID ("acct_..."); a reference, not one of our UUIDs.</summary>
    public string StripeAccountRef { get; private set; }

    public bool ChargesEnabled { get; private set; }

    public bool PayoutsEnabled { get; private set; }

    public bool DetailsSubmitted { get; private set; }

    public DateTimeOffset? OnboardingCompletedAt { get; private set; }

    public PaymentAccountStatus Status => ChargesEnabled ? PaymentAccountStatus.Ready : PaymentAccountStatus.DetailsNeeded;

    public static GymPaymentAccount Connect(Guid gymId, string stripeAccountRef) => new(gymId, stripeAccountRef);

    public void Update(bool chargesEnabled, bool payoutsEnabled, bool detailsSubmitted, DateTimeOffset at)
    {
        ChargesEnabled = chargesEnabled;
        PayoutsEnabled = payoutsEnabled;
        DetailsSubmitted = detailsSubmitted;
        if (chargesEnabled && OnboardingCompletedAt is null)
        {
            OnboardingCompletedAt = at;
        }
    }
}
