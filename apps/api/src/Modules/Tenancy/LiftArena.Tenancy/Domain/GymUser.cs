using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Tenancy.Domain;

/// <summary>
/// A person's presence at one gym (not a "membership": that word means a purchased offer). The person (User) is global;
/// roles and locations attach here, so one person can be a trainer at Gym A and a member at Gym B.
/// </summary>
internal sealed class GymUser : Entity, ITenantScoped
{
    private readonly List<GymUserRole> _roles = [];
    private readonly List<StaffLocation> _locations = [];

    private GymUser(Guid gymId, Guid userId, DateTimeOffset joinedAt)
    {
        GymId = gymId;
        UserId = userId;
        JoinedAt = joinedAt;
    }

    public Guid GymId { get; private set; }

    /// <summary>The global person (Identity module, #19). No foreign key across modules: IDs only.</summary>
    public Guid UserId { get; private set; }

    public Guid? HomeLocationId { get; private set; }

    public GymUserStatus Status { get; private set; }

    public DateTimeOffset JoinedAt { get; private set; }

    /// <summary>Visible to staff only.</summary>
    public string? Notes { get; private set; }

    public IReadOnlyCollection<GymUserRole> Roles => _roles.AsReadOnly();

    public IReadOnlyCollection<StaffLocation> Locations => _locations.AsReadOnly();

    public static GymUser Join(Guid gymId, Guid userId, DateTimeOffset now) =>
        new(gymId, userId, now) { Status = GymUserStatus.Active };

    public void AddRole(GymRole role)
    {
        if (_roles.All(r => r.Role != role))
        {
            _roles.Add(new GymUserRole(Id, GymId, role));
        }
    }

    public void AssignLocation(Guid locationId)
    {
        if (_locations.All(l => l.LocationId != locationId))
        {
            _locations.Add(new StaffLocation(Id, GymId, locationId));
        }
    }

    /// <summary>Staff can suspend someone (e.g. unpaid debts, behaviour): they keep their data but can't use the gym.</summary>
    public void Suspend() => Status = GymUserStatus.Suspended;

    public void Reinstate() => Status = GymUserStatus.Active;

    /// <summary>Leaving keeps the row (payment and attendance history stay consistent) but ends access.</summary>
    public void Leave() => Status = GymUserStatus.Left;

    /// <summary>The person deleted their account: they leave, and staff notes about them (personal data) are removed.</summary>
    public void LeaveBecauseAccountDeleted()
    {
        Status = GymUserStatus.Left;
        Notes = null;
    }
}

internal enum GymUserStatus
{
    Active,
    Suspended,
    Left,
}

/// <summary>One role of a person at a gym. Carries GymId too, so the same RLS policy works without joins.</summary>
internal sealed class GymUserRole : Audited, ITenantScoped
{
    public GymUserRole(Guid gymUserId, Guid gymId, GymRole role)
    {
        GymUserId = gymUserId;
        GymId = gymId;
        Role = role;
    }

    public Guid GymUserId { get; private set; }

    public Guid GymId { get; private set; }

    public GymRole Role { get; private set; }
}

/// <summary>A location where a staff member works (Managers, FrontDesk, Trainers, Specialists act only there).</summary>
internal sealed class StaffLocation : Audited, ITenantScoped
{
    public StaffLocation(Guid gymUserId, Guid gymId, Guid locationId)
    {
        GymUserId = gymUserId;
        GymId = gymId;
        LocationId = locationId;
    }

    public Guid GymUserId { get; private set; }

    public Guid GymId { get; private set; }

    public Guid LocationId { get; private set; }
}
