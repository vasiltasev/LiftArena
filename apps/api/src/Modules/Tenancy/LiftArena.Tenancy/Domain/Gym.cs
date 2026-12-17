using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Contracts;

namespace LiftArena.Tenancy.Domain;

/// <summary>
/// A gym is a tenant. Business rules about its lifecycle live here, not in handlers. Not tenant-scoped itself: it is
/// the tenant, and its public page is read without one.
/// </summary>
internal sealed class Gym : Entity, IVersioned, INotTenantScoped
{
    public const int TrialDays = 14;

    /// <summary>Most a person may own while never having paid (anti-abuse: no endless free trials).</summary>
    public const int MaxTrialGymsPerOwner = 2;

    /// <summary>Gym languages: content the gym types is in one of these, and emails fall back to it.</summary>
    public static readonly IReadOnlyList<string> Languages = ["mk", "en"];

    /// <summary>MKD only for now (CLAUDE.md: prices in MKD); the column keeps other currencies possible.</summary>
    public const string DefaultCurrency = "MKD";

    public const string SkopjeTimeZone = "Europe/Skopje";

    private Gym(string slug, string name, string? tagline, string defaultTimeZone, string defaultLanguage)
    {
        Slug = slug;
        Name = name;
        Tagline = tagline;
        DefaultTimeZone = defaultTimeZone;
        DefaultLanguage = defaultLanguage;
        Currency = DefaultCurrency;
    }

    public string Slug { get; private set; }

    public string Name { get; private set; }

    public string? Tagline { get; private set; }

    /// <summary>IANA name. New locations default to it; each location keeps its own.</summary>
    public string DefaultTimeZone { get; private set; }

    /// <summary>ISO 4217, from the gym: every price at this gym is in it.</summary>
    public string Currency { get; private set; }

    /// <summary>"mk" or "en": for messages to people who haven't chosen a language.</summary>
    public string DefaultLanguage { get; private set; }

    public GymStatus Status { get; private set; }

    /// <summary>The owner chose "skip" on the wizard's "Invite staff" step (a solo gym), so the checklist can finish.</summary>
    public DateTimeOffset? StaffStepSkippedAt { get; private set; }

    /// <summary>The owner chose "cash and bank transfer only" in the setup checklist (no Stripe account).</summary>
    public DateTimeOffset? ManualPaymentsOnlyAt { get; private set; }

    public DateTimeOffset? TrialEndsAt { get; private set; }

    /// <summary>A plan paid by bank transfer (#38): the gym works until then, read-only after. Null for card subscriptions.</summary>
    public DateTimeOffset? PaidUntil { get; private set; }

    /// <summary>The last trial reminder sent (days left), so the daily job sends each reminder once.</summary>
    public int? LastTrialReminderDays { get; private set; }

    /// <summary>Postgres xmin: the gym's settings will be edited through forms with ETags.</summary>
    public uint Version { get; private set; }

    /// <summary>Self-serve onboarding: a new gym starts a 14-day trial, no card needed.</summary>
    public static Gym StartTrial(string slug, string name, string? tagline, string defaultTimeZone, string defaultLanguage, DateTimeOffset now)
    {
        var gym = new Gym(slug, name.Trim(), tagline, defaultTimeZone, defaultLanguage)
        {
            Status = GymStatus.Trial,
            TrialEndsAt = now.AddDays(TrialDays),
        };

        // Saved to the outbox together with the gym (same transaction), delivered to subscribers afterwards.
        gym.Raise(new GymCreated(gym.Id, slug, name, now));
        return gym;
    }

    /// <summary>The slug never changes: printed QR posters and shared links point to it.</summary>
    public void ChangeDetails(string? name, string? tagline, string? defaultTimeZone, string? defaultLanguage)
    {
        Name = name?.Trim() ?? Name;
        Tagline = tagline is null ? Tagline : tagline.Trim() is { Length: > 0 } t ? t : null;
        DefaultTimeZone = defaultTimeZone ?? DefaultTimeZone;
        DefaultLanguage = defaultLanguage ?? DefaultLanguage;
    }

    public void SkipStaffStep(DateTimeOffset now) => StaffStepSkippedAt ??= now;

    public void ChooseManualPaymentsOnly(DateTimeOffset now) => ManualPaymentsOnlyAt ??= now;

    /// <summary>A LiftArena plan is paid (#38): by card (no end date: Stripe keeps it in step) or by bank transfer until a day.</summary>
    public void Activate(DateTimeOffset? paidUntil = null)
    {
        Status = GymStatus.Active;
        TrialEndsAt = null;
        PaidUntil = paidUntil;
    }

    /// <summary>The platform payment failed: an active gym becomes PastDue and its owners hear about it (#167).</summary>
    public void MarkPastDue(DateTimeOffset at)
    {
        if (Status == GymStatus.Active)
        {
            Status = GymStatus.PastDue;
            Raise(new PlatformPaymentFailed(Id, at));
        }
    }

    public void CancelSubscription() => Status = GymStatus.Cancelled;

    public void Suspend() => Status = GymStatus.Suspended;

    /// <summary>
    /// The daily trial reminder (#38): raises <see cref="TrialEndingSoon"/> once for each of the given days left. Returns
    /// whether a reminder is due.
    /// </summary>
    public bool RemindTrialEnding(int daysLeft, DateTimeOffset now)
    {
        if (Status != GymStatus.Trial || TrialEndsAt is not { } endsAt || LastTrialReminderDays == daysLeft)
        {
            return false;
        }

        LastTrialReminderDays = daysLeft;
        Raise(new TrialEndingSoon(Id, daysLeft, endsAt, now));
        return true;
    }

    /// <summary>
    /// Whether the public page and member sign-up are available. A trial that has run out counts as suspended even
    /// before the nightly job updates the status, so the answer never depends on when a job last ran.
    /// </summary>
    public bool IsPubliclyVisible(DateTimeOffset now) => IsOperating(Status, TrialEndsAt, PaidUntil, now);

    /// <summary>
    /// Suspended, cancelled or trial ended: the gym's data stays readable but nothing can be changed (CLAUDE.md,
    /// onboarding: "trial ends without a subscription → read-only, data kept"). Past due still works (grace period).
    /// </summary>
    public bool IsReadOnly(DateTimeOffset now) => !IsOperating(Status, TrialEndsAt, PaidUntil, now);

    /// <summary>Static so the tenant filter can evaluate cached values without loading the entity.</summary>
    public static bool IsOperating(GymStatus status, DateTimeOffset? trialEndsAt, DateTimeOffset? paidUntil, DateTimeOffset now) => status switch
    {
        GymStatus.Active or GymStatus.PastDue => paidUntil is null || paidUntil > now,
        GymStatus.Trial => trialEndsAt > now,
        _ => false,
    };
}
