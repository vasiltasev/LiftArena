namespace LiftArena.Billing.Contracts;

/// <summary>What other modules may ask Billing. They never read Billing's tables directly.</summary>
public interface IBillingApi
{
    /// <summary>Whether the gym offers anything members can buy (the onboarding checklist's "Services and offers" step).</summary>
    Task<bool> HasActiveOffersAsync(Guid gymId, CancellationToken cancellationToken);
}
