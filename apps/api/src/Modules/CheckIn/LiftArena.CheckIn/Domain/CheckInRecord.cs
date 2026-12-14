using LiftArena.CheckIn.Contracts;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.CheckIn.Domain;

internal enum CheckInMethod
{
    QrFrontDesk,
    QrKiosk,
    Manual,
}

internal enum CheckInResult
{
    Allowed,
    Denied,
}

/// <summary>Why the door stayed closed. Shown to the desk (and the kiosk) in plain words; stored for the history.</summary>
internal enum DenialReason
{
    InvalidCode,
    ExpiredCode,
    AlreadyUsed,
    AccountSuspended,
    WaiverNotSigned,
    NoAccessService,
    NoActiveMembership,
    PaymentOverdue,
    MembershipFrozen,
    NotValidAtThisLocation,
    AllowanceUsedUp,

    /// <summary>A TimeClock code (#131) of someone who isn't staff at this location.</summary>
    NotStaffHere,

    /// <summary>A facility booked in slots (#127): no booking of this person now or starting within 15 minutes.</summary>
    NoFacilityBooking,
}

/// <summary>
/// One attempt to get in (#41, #43): allowed or denied, with the reason. Denied attempts are kept too (the desk's feed,
/// "why can't I get in?"). An unknown or forged code has no person: nothing is revealed about who it claims to be.
/// </summary>
internal sealed class CheckInRecord : Entity, ITenantScoped
{
    private CheckInRecord(Guid gymId, Guid locationId, DateTimeOffset checkedInAt, CheckInMethod method)
    {
        GymId = gymId;
        LocationId = locationId;
        CheckedInAt = checkedInAt;
        Method = method;
    }

    public Guid GymId { get; private set; }

    public Guid LocationId { get; private set; }

    public Guid? GymUserId { get; private set; }

    public Guid? ServiceId { get; private set; }

    public DateTimeOffset CheckedInAt { get; private set; }

    public CheckInMethod Method { get; private set; }

    public CheckInResult Result { get; private set; }

    public DenialReason? DenialReason { get; private set; }

    public Guid? MemberPlanId { get; private set; }

    /// <summary>Same local day, same service, already let in once: no second visit charged.</summary>
    public bool IsReentry { get; private set; }

    /// <summary>Let in during the payment grace period: the desk sees a warning.</summary>
    public bool InGracePeriod { get; private set; }

    public Guid? ScannedByGymUserId { get; private set; }

    public Guid? DeviceId { get; private set; }

    public static CheckInRecord Start(
        Guid gymId, Guid locationId, DateTimeOffset at, CheckInMethod method, Guid? scannedBy, Guid? deviceId) =>
        new(gymId, locationId, at, method) { ScannedByGymUserId = scannedBy, DeviceId = deviceId };

    public CheckInRecord For(Guid gymUserId, Guid? serviceId)
    {
        GymUserId = gymUserId;
        ServiceId = serviceId;
        return this;
    }

    public CheckInRecord Deny(DenialReason reason)
    {
        Result = CheckInResult.Denied;
        DenialReason = reason;
        return this;
    }

    /// <summary>What's left of a limited allowance after this use ("3 sauna visits left"); only for the answer, not stored.</summary>
    public int? RemainingAfter { get; private set; }

    public CheckInRecord Allow(Guid? memberPlanId, bool reentry, bool inGracePeriod, int? remaining = null, bool gymEntry = true)
    {
        Result = CheckInResult.Allowed;
        MemberPlanId = memberPlanId;
        IsReentry = reentry;
        InGracePeriod = inGracePeriod;
        RemainingAfter = remaining;
        Raise(new CheckedIn(Id, GymId, LocationId, GymUserId!.Value, CheckedInAt, gymEntry));
        return this;
    }
}
