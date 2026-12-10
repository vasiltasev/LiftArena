using System.Text.RegularExpressions;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Billing.Domain;

internal enum PromoDuration
{
    /// <summary>Only the first payment.</summary>
    Once,

    /// <summary>The first <see cref="PromoCode.DurationMonths"/> months of a subscription.</summary>
    Repeating,

    /// <summary>Every payment of the subscription.</summary>
    Forever,
}

/// <summary>
/// A promo code (#35) a member types when buying by card: percent or amount off the offer's price (never the joining fee),
/// for chosen offers, with an optional limit and expiry. Each member can use a code once at a gym. On Stripe it becomes a
/// coupon on the gym's connected account, created at the first use; the limits are checked here, not by Stripe.
/// </summary>
internal sealed partial class PromoCode : Entity, ITenantScoped
{
    private readonly List<PromoCodePlan> _plans = [];

    private PromoCode(Guid gymId, string code)
    {
        GymId = gymId;
        Code = code;
    }

    public Guid GymId { get; private set; }

    /// <summary>Upper case, letters / digits / dashes; unique per gym.</summary>
    public string Code { get; private set; }

    public int? PercentOff { get; private set; }

    /// <summary>Zero for percent codes (the shared Money mapping is never null).</summary>
    public Money AmountOff { get; private set; }

    public bool IsPercent => PercentOff is not null;

    public PromoDuration Duration { get; private set; }

    public int? DurationMonths { get; private set; }

    public int? MaxRedemptions { get; private set; }

    public DateTimeOffset? ExpiresAt { get; private set; }

    public bool IsActive { get; private set; } = true;

    public string? StripeCouponRef { get; private set; }

    public IReadOnlyCollection<PromoCodePlan> Plans => _plans.AsReadOnly();

    public static string Normalize(string code) => code.Trim().ToUpperInvariant();

    public static bool IsValidCode(string code) => CodePattern().IsMatch(code);

    public static PromoCode Create(
        Guid gymId, string code, int? percentOff, Money? amountOff, PromoDuration duration, int? durationMonths, int? maxRedemptions, DateTimeOffset? expiresAt,
        IEnumerable<Guid> planIds)
    {
        var promo = new PromoCode(gymId, Normalize(code))
        {
            PercentOff = percentOff,
            AmountOff = percentOff is null && amountOff is { } amount ? amount : Money.Zero(amountOff?.Currency ?? "MKD"),
            Duration = duration,
            DurationMonths = duration == PromoDuration.Repeating ? durationMonths : null,
            MaxRedemptions = maxRedemptions,
            ExpiresAt = expiresAt,
        };
        promo._plans.AddRange(planIds.Distinct().Select(p => new PromoCodePlan(promo.Id, p, gymId)));
        return promo;
    }

    public void SetActive(bool active) => IsActive = active;

    public void LinkCoupon(string couponRef) => StripeCouponRef = couponRef;

    /// <summary>The price after the discount (minor units; percent rounds the discount down, in the member's favour never below 1).</summary>
    public Money Apply(Money price)
    {
        var off = PercentOff is { } percent ? price.Amount * percent / 100 : Math.Min(AmountOff.Amount, price.Amount);
        return new Money(price.Amount - off, price.Currency);
    }

    [GeneratedRegex("^[A-Z0-9][A-Z0-9-]{2,29}$")]
    private static partial Regex CodePattern();
}

internal sealed class PromoCodePlan : Audited, ITenantScoped
{
    public PromoCodePlan(Guid promoCodeId, Guid planId, Guid gymId)
    {
        PromoCodeId = promoCodeId;
        PlanId = planId;
        GymId = gymId;
    }

    public Guid PromoCodeId { get; private set; }

    public Guid PlanId { get; private set; }

    public Guid GymId { get; private set; }
}

/// <summary>Why a code can't be used for this purchase (one translatable code each).</summary>
internal static class PromoRules
{
    public static Error? Check(PromoCode? promo, Plan plan, DateTimeOffset now, int timesUsed, bool usedByThisMember)
    {
        if (promo is null || !promo.IsActive || (promo.ExpiresAt is { } expires && expires <= now) || promo.Plans.All(p => p.PlanId != plan.Id))
        {
            return BillingErrors.PromoInvalid;
        }

        if (promo.MaxRedemptions is { } max && timesUsed >= max)
        {
            return BillingErrors.PromoUsedUp;
        }

        if (usedByThisMember)
        {
            return BillingErrors.PromoAlreadyUsed;
        }

        // A free payment has nothing for the Payment Sheet to confirm: codes leave at least 1 minor unit to pay.
        return promo.Apply(plan.Price).Amount <= 0 || (!promo.IsPercent && promo.AmountOff.Currency != plan.Price.Currency)
            ? BillingErrors.PromoInvalid
            : null;
    }
}
