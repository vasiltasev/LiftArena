using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Tenancy.Domain;

/// <summary>
/// Every rule a gym can tune, in one row per gym (ERD "GymSettings"). Created with the defaults below when the gym is
/// created. Many are used only by later phases (booking, no-shows); the table has them all now so the settings API is
/// complete, and the Settings page shows each group when its feature exists.
/// </summary>
internal sealed class GymSettings : Audited, ITenantScoped, IVersioned
{
    private GymSettings(Guid gymId) => GymId = gymId;

    public Guid GymId { get; private set; }

    /// <summary>Days a member with a failed payment can still enter (Billing, flow 7).</summary>
    public int PaymentGracePeriodDays { get; private set; } = 3;

    public int BookingOpensDaysBefore { get; private set; } = 7;

    public int BookingClosesMinutesBefore { get; private set; } = 30;

    public int CancellationCutoffHours { get; private set; } = 12;

    public int WaitlistPromotionCutoffHours { get; private set; } = 2;

    public int AppointmentApprovalTimeoutHours { get; private set; } = 24;

    public int MinGroupDecisionHours { get; private set; } = 3;

    public int NoShowLimit { get; private set; } = 3;

    public int NoShowWindowDays { get; private set; } = 30;

    public int NoShowBlockDays { get; private set; } = 7;

    public bool LateCancelCountsAsNoShow { get; private set; }

    /// <summary>A check-in counts as "in the gym" this long (no member check-out, Module 4).</summary>
    public int AutoCheckoutMinutes { get; private set; } = 120;

    public bool ShowOccupancyToMembers { get; private set; } = true;

    public int LateToleranceMinutes { get; private set; } = 10;

    public uint Version { get; private set; }

    public static GymSettings Defaults(Guid gymId) => new(gymId);

    public void Change(GymSettingsValues v)
    {
        ArgumentNullException.ThrowIfNull(v);
        PaymentGracePeriodDays = v.PaymentGracePeriodDays;
        BookingOpensDaysBefore = v.BookingOpensDaysBefore;
        BookingClosesMinutesBefore = v.BookingClosesMinutesBefore;
        CancellationCutoffHours = v.CancellationCutoffHours;
        WaitlistPromotionCutoffHours = v.WaitlistPromotionCutoffHours;
        AppointmentApprovalTimeoutHours = v.AppointmentApprovalTimeoutHours;
        MinGroupDecisionHours = v.MinGroupDecisionHours;
        NoShowLimit = v.NoShowLimit;
        NoShowWindowDays = v.NoShowWindowDays;
        NoShowBlockDays = v.NoShowBlockDays;
        LateCancelCountsAsNoShow = v.LateCancelCountsAsNoShow;
        AutoCheckoutMinutes = v.AutoCheckoutMinutes;
        ShowOccupancyToMembers = v.ShowOccupancyToMembers;
        LateToleranceMinutes = v.LateToleranceMinutes;
    }

    public GymSettingsValues ToValues() => new(
        PaymentGracePeriodDays, BookingOpensDaysBefore, BookingClosesMinutesBefore, CancellationCutoffHours,
        WaitlistPromotionCutoffHours, AppointmentApprovalTimeoutHours, MinGroupDecisionHours, NoShowLimit, NoShowWindowDays,
        NoShowBlockDays, LateCancelCountsAsNoShow, AutoCheckoutMinutes, ShowOccupancyToMembers, LateToleranceMinutes);
}

/// <summary>The settings as plain values: the API's request and response body.</summary>
internal sealed record GymSettingsValues(
    int PaymentGracePeriodDays,
    int BookingOpensDaysBefore,
    int BookingClosesMinutesBefore,
    int CancellationCutoffHours,
    int WaitlistPromotionCutoffHours,
    int AppointmentApprovalTimeoutHours,
    int MinGroupDecisionHours,
    int NoShowLimit,
    int NoShowWindowDays,
    int NoShowBlockDays,
    bool LateCancelCountsAsNoShow,
    int AutoCheckoutMinutes,
    bool ShowOccupancyToMembers,
    int LateToleranceMinutes);
