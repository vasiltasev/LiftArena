using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Billing.Domain;

internal enum BillingType
{
    /// <summary>Renews every <see cref="Plan.Interval"/> (a subscription).</summary>
    Recurring,

    /// <summary>Paid once, valid <see cref="Plan.ValidityDays"/> days (packages, day passes).</summary>
    OneTime,
}

internal enum BillingInterval
{
    Month,
    Year,
}

internal enum LocationAccess
{
    AllLocations,
    SelectedLocations,
}

internal enum AllowanceType
{
    Unlimited,

    /// <summary>N per day / week / month.</summary>
    PerPeriod,

    /// <summary>N over the offer's whole validity (e.g. 12 PT sessions).</summary>
    Total,
}

internal enum AllowancePeriod
{
    Day,
    Week,
    Month,
}

/// <summary>Everything an offer is made of; the validator checks the combination before it reaches the entity.</summary>
internal sealed record PlanDetails(
    string Name,
    string? Description,
    Money Price,
    BillingType BillingType,
    BillingInterval? Interval,
    int? ValidityDays,
    LocationAccess LocationAccess,
    IReadOnlyList<Guid> LocationIds,
    int MinimumCommitmentMonths,
    int MaxFreezeDaysPerYear,
    Money JoiningFee,
    IReadOnlyList<EntitlementDetails> Entitlements);

internal sealed record EntitlementDetails(Guid ServiceId, AllowanceType AllowanceType, int? Quantity, AllowancePeriod? Period);

/// <summary>
/// An offer (#31, "Plan" in the ERD): what members buy. It packages services with limits. Edited with ETags (two
/// managers can't overwrite each other); archived instead of deleted, because members' purchases point to it. A price
/// change doesn't touch existing members: their purchase keeps a copy of the price (MemberPlan, #32).
/// </summary>
internal sealed class Plan : Entity, ITenantScoped, IVersioned
{
    private readonly List<PlanEntitlement> _entitlements = [];
    private readonly List<PlanLocation> _locations = [];

    private Plan(Guid gymId, string name)
    {
        GymId = gymId;
        Name = name;
    }

    public Guid GymId { get; private set; }

    public string Name { get; private set; }

    public string? Description { get; private set; }

    public Money Price { get; private set; }

    public BillingType BillingType { get; private set; }

    public BillingInterval? Interval { get; private set; }

    public int? ValidityDays { get; private set; }

    public LocationAccess LocationAccess { get; private set; }

    /// <summary>0 = none. Cancelling before then needs an Owner / Manager override (Module 2 rules).</summary>
    public int MinimumCommitmentMonths { get; private set; }

    /// <summary>0 = freezing not allowed.</summary>
    public int MaxFreezeDaysPerYear { get; private set; }

    /// <summary>Charged once with the first payment; 0 = none.</summary>
    public Money JoiningFee { get; private set; }

    public bool IsActive { get; private set; } = true;

    /// <summary>The offer as a Stripe product on the gym's connected account (#35), created at the first card purchase.</summary>
    public string? StripeProductRef { get; private set; }

    /// <summary>
    /// The Stripe price for the current price and interval. Stripe prices can't change, so a new one is created when
    /// <see cref="StripePriceKey"/> no longer matches; members on the old price keep paying it (the price snapshot rule).
    /// </summary>
    public string? StripePriceRef { get; private set; }

    /// <summary>What <see cref="StripePriceRef"/> was made for, e.g. "180000 MKD Month".</summary>
    public string? StripePriceKey { get; private set; }

    public string CurrentPriceKey => $"{Price.Amount} {Price.Currency} {(BillingType == BillingType.Recurring ? Interval?.ToString() : "Once")}";

    public bool NeedsStripePrice => StripePriceRef is null || StripePriceKey != CurrentPriceKey;

    public void LinkStripeProduct(string productRef) => StripeProductRef = productRef;

    public void LinkStripePrice(string priceRef)
    {
        StripePriceRef = priceRef;
        StripePriceKey = CurrentPriceKey;
    }

    public uint Version { get; private set; }

    public IReadOnlyCollection<PlanEntitlement> Entitlements => _entitlements.AsReadOnly();

    public IReadOnlyCollection<PlanLocation> Locations => _locations.AsReadOnly();

    public static Plan Create(Guid gymId, PlanDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        var plan = new Plan(gymId, details.Name.Trim());
        plan.Change(details);
        return plan;
    }

    public void Change(PlanDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        var recurring = details.BillingType == BillingType.Recurring;
        Name = details.Name.Trim();
        Description = string.IsNullOrWhiteSpace(details.Description) ? null : details.Description.Trim();
        Price = details.Price;
        BillingType = details.BillingType;
        Interval = recurring ? details.Interval : null;
        ValidityDays = recurring ? null : details.ValidityDays;
        LocationAccess = details.LocationAccess;
        MinimumCommitmentMonths = recurring ? details.MinimumCommitmentMonths : 0;
        MaxFreezeDaysPerYear = recurring ? details.MaxFreezeDaysPerYear : 0;
        JoiningFee = details.JoiningFee;
        SyncEntitlements(details.Entitlements);
        SyncLocations(details.LocationAccess == LocationAccess.SelectedLocations ? details.LocationIds : []);
    }

    public void Archive() => IsActive = false;

    public void Restore() => IsActive = true;

    /// <summary>Updates rows in place (same service → same row), so EF never sees a removed and a re-added row with one key.</summary>
    private void SyncEntitlements(IReadOnlyList<EntitlementDetails> wanted)
    {
        _entitlements.RemoveAll(e => wanted.All(w => w.ServiceId != e.ServiceId));
        foreach (var w in wanted)
        {
            var quantity = w.AllowanceType == AllowanceType.Unlimited ? null : w.Quantity;
            var period = w.AllowanceType == AllowanceType.PerPeriod ? w.Period : null;
            if (_entitlements.FirstOrDefault(e => e.ServiceId == w.ServiceId) is { } existing)
            {
                existing.Change(w.AllowanceType, quantity, period);
            }
            else
            {
                _entitlements.Add(new PlanEntitlement(Id, GymId, w.ServiceId, w.AllowanceType, quantity, period));
            }
        }
    }

    private void SyncLocations(IReadOnlyList<Guid> wanted)
    {
        _locations.RemoveAll(l => !wanted.Contains(l.LocationId));
        foreach (var locationId in wanted.Distinct().Where(id => _locations.All(l => l.LocationId != id)))
        {
            _locations.Add(new PlanLocation(Id, GymId, locationId));
        }
    }
}

/// <summary>One service in an offer and how much of it: unlimited, N per period, or N in total.</summary>
internal sealed class PlanEntitlement : Audited, ITenantScoped
{
    public PlanEntitlement(Guid planId, Guid gymId, Guid serviceId, AllowanceType allowanceType, int? quantity, AllowancePeriod? period)
    {
        PlanId = planId;
        GymId = gymId;
        ServiceId = serviceId;
        AllowanceType = allowanceType;
        Quantity = quantity;
        Period = period;
    }

    public Guid PlanId { get; private set; }

    public Guid GymId { get; private set; }

    public Guid ServiceId { get; private set; }

    public AllowanceType AllowanceType { get; private set; }

    public int? Quantity { get; private set; }

    public AllowancePeriod? Period { get; private set; }

    public void Change(AllowanceType allowanceType, int? quantity, AllowancePeriod? period)
    {
        AllowanceType = allowanceType;
        Quantity = quantity;
        Period = period;
    }
}

/// <summary>A location an offer is valid at, when it isn't valid everywhere. Location IDs only: locations live in Tenancy.</summary>
internal sealed class PlanLocation : Audited, ITenantScoped
{
    public PlanLocation(Guid planId, Guid gymId, Guid locationId)
    {
        PlanId = planId;
        GymId = gymId;
        LocationId = locationId;
    }

    public Guid PlanId { get; private set; }

    public Guid GymId { get; private set; }

    public Guid LocationId { get; private set; }
}
