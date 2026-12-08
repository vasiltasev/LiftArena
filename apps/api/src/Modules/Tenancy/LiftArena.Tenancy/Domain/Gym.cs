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

    private Gym(string slug, string name, string? tagline)
    {
        Slug = slug;
        Name = name;
        Tagline = tagline;
    }

    public string Slug { get; private set; }

    public string Name { get; private set; }

    public string? Tagline { get; private set; }

    public GymStatus Status { get; private set; }

    public DateTimeOffset? TrialEndsAt { get; private set; }

    /// <summary>Postgres xmin: the gym's settings will be edited through forms with ETags.</summary>
    public uint Version { get; private set; }

    /// <summary>Self-serve onboarding: a new gym starts a 14-day trial, no card needed.</summary>
    public static Gym StartTrial(string slug, string name, string? tagline, DateTimeOffset now)
    {
        var gym = new Gym(slug, name, tagline) { Status = GymStatus.Trial, TrialEndsAt = now.AddDays(TrialDays) };

        // Saved to the outbox together with the gym (same transaction), delivered to subscribers afterwards.
        gym.Raise(new GymCreated(gym.Id, slug, name, now));
        return gym;
    }

    public void Activate()
    {
        Status = GymStatus.Active;
        TrialEndsAt = null;
    }

    public void Suspend() => Status = GymStatus.Suspended;

    /// <summary>
    /// Whether the public page and member sign-up are available. A trial that has run out counts as suspended even
    /// before the nightly job updates the status, so the answer never depends on when a job last ran.
    /// </summary>
    public bool IsPubliclyVisible(DateTimeOffset now) => IsOperating(Status, TrialEndsAt, now);

    /// <summary>
    /// Suspended, cancelled or trial ended: the gym's data stays readable but nothing can be changed (CLAUDE.md,
    /// onboarding: "trial ends without a subscription → read-only, data kept"). Past due still works (grace period).
    /// </summary>
    public bool IsReadOnly(DateTimeOffset now) => !IsOperating(Status, TrialEndsAt, now);

    /// <summary>Static so the tenant filter can evaluate cached values without loading the entity.</summary>
    public static bool IsOperating(GymStatus status, DateTimeOffset? trialEndsAt, DateTimeOffset now) => status switch
    {
        GymStatus.Active or GymStatus.PastDue => true,
        GymStatus.Trial => trialEndsAt > now,
        _ => false,
    };
}
