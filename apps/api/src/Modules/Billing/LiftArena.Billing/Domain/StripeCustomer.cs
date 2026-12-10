using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Billing.Domain;

/// <summary>
/// A member as a Stripe customer on the gym's connected account (#35): one per person per gym, created at their first card
/// purchase, so their subscriptions, invoices and saved card stay together in the gym's Stripe dashboard.
/// </summary>
internal sealed class StripeCustomer : Audited, ITenantScoped
{
    private StripeCustomer(Guid gymId, Guid gymUserId, string customerRef)
    {
        GymId = gymId;
        GymUserId = gymUserId;
        CustomerRef = customerRef;
    }

    public Guid GymId { get; private set; }

    public Guid GymUserId { get; private set; }

    /// <summary>Stripe's customer ID ("cus_...").</summary>
    public string CustomerRef { get; private set; }

    public static StripeCustomer Create(Guid gymId, Guid gymUserId, string customerRef) => new(gymId, gymUserId, customerRef);
}
