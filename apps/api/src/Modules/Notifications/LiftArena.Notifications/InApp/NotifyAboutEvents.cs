using LiftArena.Billing.Contracts;
using LiftArena.Notifications.Domain;
using LiftArena.Scheduling.Contracts;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Contracts;

namespace LiftArena.Notifications.InApp;

/// <summary>
/// Outbox handlers turning Scheduling and Billing events into notifications (#164): who hears what, and where tapping
/// it leads. Each recipient gets the text in their own language. Runs with the event's gym selected.
/// </summary>
internal sealed class NotifyAboutEvents(NotificationWriter writer, ISchedulingApi scheduling, ITenancyApi tenancy, ITenantContext tenant)
    : IDomainEventHandler<ClassBooked>, IDomainEventHandler<BookingCancelled>, IDomainEventHandler<WaitlistPromoted>,
      IDomainEventHandler<SpotOpenToClaim>, IDomainEventHandler<ClassCancelled>, IDomainEventHandler<MinimumGroupChecked>,
      IDomainEventHandler<AppointmentRequested>, IDomainEventHandler<AppointmentConfirmed>, IDomainEventHandler<AppointmentDeclined>,
      IDomainEventHandler<AppointmentExpired>, IDomainEventHandler<AppointmentCancelled>, IDomainEventHandler<MemberBlockedFromBooking>,
      IDomainEventHandler<TrainerChangeScheduled>, IDomainEventHandler<TrainerChangeCancelled>, IDomainEventHandler<TrainerReassigned>,
      IDomainEventHandler<ClassStartingSoon>, IDomainEventHandler<AppointmentStartingSoon>, IDomainEventHandler<MemberPaymentFailed>,
      IDomainEventHandler<MembershipExpiringSoon>, IDomainEventHandler<GracePeriodEnding>, IDomainEventHandler<PlatformPaymentFailed>
{
    private Guid Gym => tenant.GymId!.Value;

    public Task HandleAsync(ClassBooked e, CancellationToken ct) =>
        ActivityAsync(e.GymUserId, "class_booked", NotificationCategory.Bookings, $"class_booked:{e.BookingId}", e.ClassSessionId, $"class/{e.ClassSessionId}", ct);

    public Task HandleAsync(BookingCancelled e, CancellationToken ct) =>
        ActivityAsync(e.GymUserId, "booking_cancelled", NotificationCategory.Bookings, $"booking_cancelled:{e.BookingId}", e.ClassSessionId, $"class/{e.ClassSessionId}", ct,
            lang => new() { ["late"] = e.Late ? (lang == "mk" ? "Откажано доцна: часот се смета за искористен." : "Cancelled late: the class counts as used.") : "" });

    public Task HandleAsync(WaitlistPromoted e, CancellationToken ct) =>
        ActivityAsync(e.GymUserId, "waitlist_promoted", NotificationCategory.WaitlistBooked, $"waitlist_promoted:{e.EntryId}", e.ClassSessionId, $"class/{e.ClassSessionId}", ct);

    public async Task HandleAsync(SpotOpenToClaim e, CancellationToken ct)
    {
        foreach (var person in e.WaitingGymUserIds)
        {
            await ActivityAsync(person, "spot_open_to_claim", NotificationCategory.SpotToClaim, $"spot_open:{e.ClassSessionId}:{e.OccurredAt.UtcTicks}", e.ClassSessionId, $"class/{e.ClassSessionId}", ct);
        }
    }

    public async Task HandleAsync(ClassCancelled e, CancellationToken ct)
    {
        foreach (var person in e.BookedGymUserIds)
        {
            await ActivityAsync(person, "class_cancelled", NotificationCategory.ClassCancelled, $"class_cancelled:{e.ClassSessionId}", e.ClassSessionId, $"class/{e.ClassSessionId}", ct,
                lang => new() { ["reason"] = e.Reason is null or "MinimumNotReached" ? (e.Reason is null ? "" : lang == "mk" ? "Премалку луѓе се пријавија. " : "Too few people booked. ") : $"{e.Reason}. " });
        }
    }

    public Task HandleAsync(MinimumGroupChecked e, CancellationToken ct) =>
        ActivityAsync(e.TrainerGymUserId, e.Runs ? "minimum_runs" : "minimum_cancelled", NotificationCategory.StaffClasses, $"minimum:{e.ClassSessionId}", e.ClassSessionId,
            $"staff/roster/{e.ClassSessionId}", ct, _ => new() { ["booked"] = $"{e.Booked}", ["minimum"] = $"{e.Minimum}" });

    public Task HandleAsync(AppointmentRequested e, CancellationToken ct) =>
        AppointmentAsync(e.ProviderGymUserId, e.MemberGymUserId, "appointment_requested", NotificationCategory.AppointmentRequests, $"appt_requested:{e.AppointmentId}", e.AppointmentId, "requests", ct);

    public Task HandleAsync(AppointmentConfirmed e, CancellationToken ct) =>
        AppointmentAsync(e.MemberGymUserId, e.ProviderGymUserId, "appointment_confirmed", NotificationCategory.AppointmentUpdates, $"appt_confirmed:{e.AppointmentId}", e.AppointmentId, "appointments", ct);

    public Task HandleAsync(AppointmentDeclined e, CancellationToken ct) =>
        AppointmentAsync(e.MemberGymUserId, e.ProviderGymUserId, "appointment_declined", NotificationCategory.AppointmentUpdates, $"appt_declined:{e.AppointmentId}", e.AppointmentId, "appointments", ct);

    public Task HandleAsync(AppointmentExpired e, CancellationToken ct) =>
        AppointmentAsync(e.MemberGymUserId, e.ProviderGymUserId, "appointment_expired", NotificationCategory.AppointmentUpdates, $"appt_expired:{e.AppointmentId}", e.AppointmentId, "appointments", ct);

    public Task HandleAsync(AppointmentCancelled e, CancellationToken ct)
    {
        // The other side hears: the member cancelled → the provider; the provider or a manager cancelled → the member.
        var (to, link) = e.CancelledByGymUserId == e.MemberGymUserId ? (e.ProviderGymUserId, "requests") : (e.MemberGymUserId, "appointments");
        return AppointmentAsync(to, e.CancelledByGymUserId, "appointment_cancelled", NotificationCategory.AppointmentUpdates, $"appt_cancelled:{e.AppointmentId}", e.AppointmentId, link, ct);
    }

    public async Task HandleAsync(MemberBlockedFromBooking e, CancellationToken ct)
    {
        var lang = await writer.LanguageOfAsync(Gym, e.GymUserId, ct);
        await writer.NotifyAsync(Gym, e.GymUserId, "member_blocked", NotificationCategory.BookingBlocked, $"blocked:{e.RestrictionId}",
            new Dictionary<string, string> { ["until"] = await writer.DateAsync(Gym, e.Until, lang, ct), ["count"] = $"{e.NoShows}" }, "bookings", ct);
    }

    public async Task HandleAsync(TrainerChangeScheduled e, CancellationToken ct)
    {
        await PersonAsync(e.MemberGymUserId, "trainer_change_member", e.ToTrainerGymUserId, e.From, $"trainer_change:{e.MemberPlanId}:{e.OccurredAt.UtcTicks}", $"membership/{e.MemberPlanId}", ct);
        await PersonAsync(e.ToTrainerGymUserId, "trainer_change_joining", e.MemberGymUserId, e.From, $"trainer_change:{e.MemberPlanId}:{e.OccurredAt.UtcTicks}", "members", ct);
        await PersonAsync(e.FromTrainerGymUserId, "trainer_change_leaving", e.MemberGymUserId, e.From, $"trainer_change:{e.MemberPlanId}:{e.OccurredAt.UtcTicks}", "members", ct);
    }

    public async Task HandleAsync(TrainerChangeCancelled e, CancellationToken ct)
    {
        await PersonAsync(e.ToTrainerGymUserId, "trainer_change_cancelled", e.MemberGymUserId, e.OccurredAt, $"trainer_change_cancelled:{e.MemberPlanId}:{e.OccurredAt.UtcTicks}", "members", ct);
        await PersonAsync(e.FromTrainerGymUserId, "trainer_change_cancelled", e.MemberGymUserId, e.OccurredAt, $"trainer_change_cancelled:{e.MemberPlanId}:{e.OccurredAt.UtcTicks}", "members", ct);
    }

    public async Task HandleAsync(TrainerReassigned e, CancellationToken ct)
    {
        await PersonAsync(e.MemberGymUserId, "trainer_reassigned_member", e.ToTrainerGymUserId, e.OccurredAt, $"reassigned:{e.MemberPlanId}:{e.OccurredAt.UtcTicks}", $"membership/{e.MemberPlanId}", ct);
        await PersonAsync(e.ToTrainerGymUserId, "trainer_reassigned_trainer", e.MemberGymUserId, e.OccurredAt, $"reassigned:{e.MemberPlanId}:{e.OccurredAt.UtcTicks}", "members", ct);
        if (e.FromTrainerGymUserId is { } from)
        {
            await PersonAsync(from, "trainer_change_leaving", e.MemberGymUserId, e.OccurredAt, $"reassigned:{e.MemberPlanId}:{e.OccurredAt.UtcTicks}", "members", ct);
        }
    }

    public Task HandleAsync(ClassStartingSoon e, CancellationToken ct) =>
        ActivityAsync(e.GymUserId, "class_starting_soon", NotificationCategory.Reminders, $"reminder:{e.BookingId}", e.ClassSessionId, $"class/{e.ClassSessionId}", ct);

    public Task HandleAsync(AppointmentStartingSoon e, CancellationToken ct) =>
        AppointmentAsync(e.MemberGymUserId, e.ProviderGymUserId, "appointment_starting_soon", NotificationCategory.Reminders, $"reminder:{e.AppointmentId}", e.AppointmentId, "appointments", ct);

    public Task HandleAsync(MemberPaymentFailed e, CancellationToken ct) =>
        writer.NotifyAsync(Gym, e.GymUserId, "payment_failed", NotificationCategory.PaymentFailed, $"payment_failed:{e.MemberPlanId}:{e.OccurredAt.UtcTicks}",
            new Dictionary<string, string> { ["plan"] = e.PlanName }, $"membership/{e.MemberPlanId}", ct);

    public async Task HandleAsync(MembershipExpiringSoon e, CancellationToken ct)
    {
        var lang = await writer.LanguageOfAsync(Gym, e.GymUserId, ct);
        await writer.NotifyAsync(Gym, e.GymUserId, "membership_expiring", NotificationCategory.MembershipExpiring, $"expiring:{e.MemberPlanId}:{e.EndsAt.UtcTicks}",
            new Dictionary<string, string> { ["plan"] = e.PlanName, ["until"] = await writer.DateAsync(Gym, e.EndsAt, lang, ct) }, $"membership/{e.MemberPlanId}", ct);
    }

    public async Task HandleAsync(GracePeriodEnding e, CancellationToken ct)
    {
        var lang = await writer.LanguageOfAsync(Gym, e.GymUserId, ct);
        await writer.NotifyAsync(Gym, e.GymUserId, "grace_period_ending", NotificationCategory.PaymentFailed, $"grace:{e.MemberPlanId}:{e.EndsAt.UtcTicks}",
            new Dictionary<string, string> { ["plan"] = e.PlanName, ["until"] = await writer.DateAsync(Gym, e.EndsAt, lang, ct) }, $"membership/{e.MemberPlanId}", ct);
    }

    public async Task HandleAsync(PlatformPaymentFailed e, CancellationToken ct)
    {
        var gym = await tenancy.GetGymByIdAsync(e.GymId, ct);
        foreach (var owner in await tenancy.GetOwnerGymUserIdsAsync(e.GymId, ct))
        {
            await writer.NotifyAsync(e.GymId, owner, "platform_payment_failed", NotificationCategory.GymAccount, $"platform_failed:{e.GymId}:{e.OccurredAt.UtcTicks}",
                new Dictionary<string, string> { ["gym"] = gym?.Name ?? "" }, "settings/subscription", ct);
        }
    }

    // ---------- shared ----------

    private async Task ActivityAsync(
        Guid to, string type, NotificationCategory category, string key, Guid activityId, string link, CancellationToken ct,
        Func<string, Dictionary<string, string>>? extra = null)
    {
        var lang = await writer.LanguageOfAsync(Gym, to, ct);
        var activity = await scheduling.GetActivityAsync(activityId, ct);
        var values = extra?.Invoke(lang) ?? new Dictionary<string, string>();
        values["name"] = activity?.Name ?? "";
        values["when"] = await writer.WhenAsync(Gym, activity, lang, ct);
        await writer.NotifyAsync(Gym, to, type, category, key, values, link, ct);
    }

    private async Task AppointmentAsync(Guid to, Guid other, string type, NotificationCategory category, string key, Guid appointmentId, string link, CancellationToken ct)
    {
        var person = await writer.NameAsync(Gym, other, ct);
        await ActivityAsync(to, type, category, key, appointmentId, link, ct, _ => new() { ["person"] = person });
    }

    private async Task PersonAsync(Guid to, string type, Guid about, DateTimeOffset date, string key, string link, CancellationToken ct)
    {
        var lang = await writer.LanguageOfAsync(Gym, to, ct);
        var values = new Dictionary<string, string> { ["person"] = await writer.NameAsync(Gym, about, ct), ["until"] = await writer.DateAsync(Gym, date, lang, ct) };
        await writer.NotifyAsync(Gym, to, type, NotificationCategory.TrainerChanges, key, values, link, ct);
    }
}
