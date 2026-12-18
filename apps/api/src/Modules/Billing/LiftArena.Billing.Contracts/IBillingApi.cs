namespace LiftArena.Billing.Contracts;

/// <summary>What other modules may ask Billing. They never read Billing's tables directly.</summary>
public interface IBillingApi
{
    /// <summary>Whether the gym offers anything members can buy (the onboarding checklist's "Services and offers" step).</summary>
    Task<bool> HasActiveOffersAsync(Guid gymId, CancellationToken cancellationToken);

    /// <summary>The gym's Stripe account can take card payments (the checklist's payments step). Inside the gym's request.</summary>
    Task<bool> CardPaymentsReadyAsync(CancellationToken cancellationToken);

    /// <summary>All the gym's services, archived ones too (other modules check a service's kind). Inside the gym's request.</summary>
    Task<IReadOnlyList<ServiceInfo>> GetServicesAsync(CancellationToken cancellationToken);

    /// <summary>The gym's active Access services (gym floor, pool, ...), oldest first: what an entrance scan checks. Inside the gym's request.</summary>
    Task<IReadOnlyList<ServiceSummary>> GetAccessServicesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Daily notices (#167) at every gym: plans renewed by hand that end within 3 days, overdue plans whose grace period
    /// ends within a day. Each once per period; safe to run repeatedly.
    /// </summary>
    Task RunDailyNoticesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The one question every module asks (ADR 0003): may this person use this service at this location now, and which of
    /// their plans covers it? Read-only. Call it inside the gym's request (the gym is selected).
    /// </summary>
    Task<UsageDecision> CanUseAsync(Guid gymUserId, Guid serviceId, Guid locationId, DateTimeOffset at, CancellationToken cancellationToken);

    /// <summary>
    /// How many uses of a service the plan CanUse would pick has left at that moment (#188, the series warning): null =
    /// unlimited, 0 = not covered. For per-period allowances, what's left in that period.
    /// </summary>
    Task<int?> RemainingAsync(Guid gymUserId, Guid serviceId, Guid locationId, DateTimeOffset at, CancellationToken cancellationToken);

    /// <summary>
    /// Decides and records a use in one transaction, with the person's plans locked, so two scans at the same moment
    /// can't both spend the last visit. Limited allowances get a −1 in the ledger; unlimited ones nothing. Recording the
    /// same reference twice records it once.
    /// </summary>
    Task<UsageDecision> RecordUsageAsync(
        Guid gymUserId, Guid serviceId, Guid locationId, DateTimeOffset at, string referenceType, Guid referenceId, CancellationToken cancellationToken);

    /// <summary>Gives a use back (+1), e.g. a class cancelled in time. Only once per reference; nothing if it was never recorded.</summary>
    Task RefundUsageAsync(Guid memberPlanId, Guid serviceId, string referenceType, Guid referenceId, DateTimeOffset at, CancellationToken cancellationToken);

    /// <summary>
    /// The limits of the gym's LiftArena plan (#38): a paying gym its plan's; a trial (or a gym without a plan) Business
    /// limits. Null = unlimited. Safe to call from any module, with or without the gym selected.
    /// </summary>
    Task<PlatformLimits> GetPlatformLimitsAsync(Guid gymId, CancellationToken cancellationToken);

    /// <summary>
    /// How a member trains with this trainer right now (#183): "SemiPersonal", "Personal", or null when they aren't (or no
    /// longer) the trainer's member. Same rule as "My members": a semi-personal plan that ran out ends it. Call inside
    /// the gym's request.
    /// </summary>
    Task<string?> GetTrainingWithAsync(Guid trainerGymUserId, Guid memberGymUserId, DateTimeOffset at, CancellationToken cancellationToken);

    /// <summary>
    /// Announcements (#187): which of these people match the Billing part of an audience (all given parts must match).
    /// Call inside the gym's request.
    /// </summary>
    Task<IReadOnlyList<Guid>> NarrowAudienceAsync(IReadOnlyCollection<Guid> gymUserIds, BillingAudience filter, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Analytics (#189): one day of the gym's membership money, [<paramref name="start"/>, <paramref name="end"/>) being
    /// that local day. Called by the hourly analytics job with the gym selected.
    /// </summary>
    Task<BillingDayStats> GetDayStatsAsync(DateTimeOffset start, DateTimeOffset end, CancellationToken cancellationToken);

    /// <summary>
    /// Card on file at the till (#204): charges the member's saved card on the gym's connected account while the member is
    /// at the desk (off-session). The same <paramref name="idempotencyKey"/> never charges twice. Call inside the gym's
    /// request.
    /// </summary>
    Task<CardChargeResult> ChargeSavedCardAsync(Guid gymUserId, long amount, string currency, string description, string idempotencyKey, CancellationToken cancellationToken);

    /// <summary>Gives back part or all of a <see cref="ChargeSavedCardAsync"/> charge (a till refund).</summary>
    Task RefundSavedCardChargeAsync(string chargeRef, long amount, string idempotencyKey, CancellationToken cancellationToken);
}

public enum CardChargeOutcome
{
    Charged,

    /// <summary>The gym doesn't take card payments (no Stripe, or the connected account can't charge yet).</summary>
    CardPaymentsUnavailable,

    /// <summary>The member never saved a card at this gym.</summary>
    NoSavedCard,

    /// <summary>The bank refused, or the card needs the member to confirm (3-D Secure), which a desk charge can't do.</summary>
    Declined,
}

/// <param name="ChargeRef">Stripe's payment intent when charged.</param>
public sealed record CardChargeResult(CardChargeOutcome Outcome, string? ChargeRef = null);

/// <param name="PlanCode">"starter", "pro" or "business".</param>
/// <param name="AnalyticsLevel">"Basic" or "Full" (stored now, used by analytics in Phase 4).</param>
public sealed record PlatformLimits(string PlanCode, int? MaxLocations, int? MaxActiveMembers, string AnalyticsLevel);

public sealed record ServiceSummary(Guid Id, string Name);

/// <param name="ActiveMembers">People with a running plan (active, overdue or frozen) at the end of the day.</param>
/// <param name="Mrr">Monthly recurring revenue at the end of the day: monthly plans at their price, yearly at 1/12.</param>
/// <param name="Revenue">Payments that day minus refunds that day.</param>
/// <param name="RevenueByMode">"Solo", "SemiPersonal" or "Personal" (from what the offer includes).</param>
public sealed record BillingDayStats(
    int ActiveMembers, int Cancellations, long Mrr, long Revenue, string Currency,
    IReadOnlyDictionary<string, long> RevenueByOffer, IReadOnlyDictionary<string, long> RevenueByMethod, IReadOnlyDictionary<string, long> RevenueByMode);

/// <param name="Statuses">
/// Any of "Active", "Frozen", "Overdue", "Expired" (no running plan, the last one ended within <paramref name="ExpiredWithinDays"/>)
/// and "Never" (never had one).
/// </param>
/// <param name="OfferIds">Has a running plan of one of these offers.</param>
/// <param name="ServiceIds">Used one of these services since <paramref name="UsedSince"/> (check-ins, classes, sauna ...).</param>
/// <param name="TrainerGymUserIds">Trains with one of these trainers now (semi-personal or personal).</param>
public sealed record BillingAudience(
    IReadOnlyCollection<string>? Statuses = null, int? ExpiredWithinDays = null, IReadOnlyCollection<Guid>? OfferIds = null,
    IReadOnlyCollection<Guid>? ServiceIds = null, DateTimeOffset? UsedSince = null, IReadOnlyCollection<Guid>? TrainerGymUserIds = null)
{
    public bool IsEmpty => Statuses is not { Count: > 0 } && OfferIds is not { Count: > 0 } && ServiceIds is not { Count: > 0 } && TrainerGymUserIds is not { Count: > 0 };
}

/// <param name="Kind">"Access", "Class", "SemiPersonal", "Appointment" or "Facility".</param>
/// <param name="RequiresBooking">Facility only: booked in slots (true) or walk-in.</param>
/// <param name="RequiresApproval">Appointment only: the provider confirms each request.</param>
/// <param name="DurationMinutes">Appointment only: length of one appointment.</param>
public sealed record ServiceInfo(Guid Id, string Name, string Kind, bool RequiresBooking, bool IsActive, bool RequiresApproval = false, int? DurationMinutes = null);
