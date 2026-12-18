namespace LiftArena.SharedKernel.Auditing;

/// <summary>
/// Every audited action, as stable names ("Entity.WhatHappened"). They are stored in the database and translated by the
/// apps, so never rename one; add a new name instead.
/// </summary>
public static class AuditActions
{
    // Billing
    public const string PaymentRecorded = "Payment.Recorded";
    public const string PaymentRefunded = "Payment.Refunded";
    public const string CommitmentOverridden = "MemberPlan.CommitmentOverridden";
    public const string TrainerReassigned = "MemberPlan.TrainerReassigned";
    public const string OfferCreated = "Offer.Created";
    public const string OfferChanged = "Offer.Changed";

    // Sales
    public const string ProductChanged = "Product.Changed";
    public const string SaleRefunded = "Sale.Refunded";

    // Check-in
    public const string ManualCheckIn = "CheckIn.Manual";
    public const string TimeEntryCorrected = "TimeEntry.Corrected";

    // Scheduling
    public const string BookingBlockLifted = "BookingBlock.Lifted";

    // Tenancy
    public const string StaffRolesChanged = "Staff.RolesChanged";
    public const string StaffLocationsChanged = "Staff.LocationsChanged";
    public const string GymSettingsChanged = "Gym.SettingsChanged";
    public const string GymDetailsChanged = "Gym.DetailsChanged";
    public const string MemberSuspended = "Member.Suspended";
    public const string MemberReinstated = "Member.Reinstated";

    public static IReadOnlyList<string> All { get; } =
    [
        PaymentRecorded, PaymentRefunded, CommitmentOverridden, TrainerReassigned, OfferCreated, OfferChanged,
        ProductChanged, SaleRefunded, ManualCheckIn, TimeEntryCorrected, BookingBlockLifted,
        StaffRolesChanged, StaffLocationsChanged, GymSettingsChanged, GymDetailsChanged, MemberSuspended, MemberReinstated,
    ];
}
