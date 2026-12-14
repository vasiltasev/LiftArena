namespace LiftArena.Billing.Contracts;

/// <summary>Why a member may not use a service now (check-in shows these, translated, at the desk and on the kiosk).</summary>
public enum UsageDenial
{
    /// <summary>No plan of this person includes the service right now.</summary>
    NoActiveMembership,

    /// <summary>A covering plan's payment failed and the gym's grace period is over.</summary>
    PaymentOverdue,

    MembershipFrozen,

    /// <summary>A covering plan is valid only at other locations.</summary>
    NotValidAtThisLocation,

    /// <summary>A covering plan's allowance (per period or in total) is used up.</summary>
    AllowanceUsedUp,
}

/// <param name="MemberPlanId">The plan that covers it (and is charged when the use is recorded).</param>
/// <param name="InGracePeriod">Allowed, but a payment is overdue: the desk sees a warning.</param>
/// <param name="Remaining">After a recorded use: what's left of a limited allowance (e.g. "3 sauna visits left"); null = unlimited or not known.</param>
public sealed record UsageDecision(bool Allowed, Guid? MemberPlanId, UsageDenial? Denial, bool InGracePeriod = false, int? Remaining = null)
{
    public static UsageDecision Allow(Guid memberPlanId, bool inGracePeriod = false) => new(true, memberPlanId, null, inGracePeriod);

    public static UsageDecision Deny(UsageDenial reason) => new(false, null, reason);
}
