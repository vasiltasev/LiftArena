using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Tenancy.Domain;

/// <summary>
/// The few staff details Phase 1 needs (#37): how many semi-personal members a trainer takes on. One row per staff
/// member, created the first time it's changed (no row = the default). Bio, photo and specialties join in Phase 2.
/// </summary>
internal sealed class StaffProfile : Audited, ITenantScoped
{
    public const int DefaultMaxSemiPersonalClients = 15;

    private StaffProfile(Guid gymId, Guid gymUserId)
    {
        GymId = gymId;
        GymUserId = gymUserId;
    }

    public Guid GymUserId { get; private set; }

    public Guid GymId { get; private set; }

    public int MaxSemiPersonalClients { get; private set; } = DefaultMaxSemiPersonalClients;

    public static StaffProfile For(Guid gymId, Guid gymUserId) => new(gymId, gymUserId);

    public void SetMaxSemiPersonalClients(int max) => MaxSemiPersonalClients = max;
}
