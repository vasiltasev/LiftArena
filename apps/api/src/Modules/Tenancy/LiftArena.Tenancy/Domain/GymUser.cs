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

    public bool HasRole(GymRole role) => _roles.Any(r => r.Role == role);

    /// <summary>Staff roles only: replaces Owner / Manager / FrontDesk / Trainer / Specialist, keeps Member as it is.</summary>
    public void SetStaffRoles(IEnumerable<GymRole> roles)
    {
        var wanted = roles.Where(StaffInvitation.StaffRoles.Contains).ToHashSet();
        _roles.RemoveAll(r => StaffInvitation.StaffRoles.Contains(r.Role) && !wanted.Contains(r.Role));
        foreach (var role in wanted)
        {
            AddRole(role);
        }
    }

    /// <summary>Where a staff member works; replaces the whole set.</summary>
    public void SetLocations(IEnumerable<Guid> locationIds)
    {
        var wanted = locationIds.ToHashSet();
        _locations.RemoveAll(l => !wanted.Contains(l.LocationId));
        foreach (var locationId in wanted)
        {
            AssignLocation(locationId);
        }
    }

    /// <summary>
    /// Removed from the staff: staff roles and locations go; a person who is also a member stays a member. With no role
    /// left they leave the gym (the row stays for history).
    /// </summary>
    public void RemoveFromStaff()
    {
        SetStaffRoles([]);
        _locations.Clear();
        if (_roles.Count == 0)
        {
            Leave();
        }
    }

    /// <summary>Someone who left comes back (e.g. accepts a staff invitation): active again, old roles stay removed.</summary>
    public void Rejoin()
    {
        if (Status == GymUserStatus.Left)
        {
            Status = GymUserStatus.Active;
        }
    }

    public void AssignLocation(Guid locationId)
    {
        if (_locations.All(l => l.LocationId != locationId))
        {
            _locations.Add(new StaffLocation(Id, GymId, locationId));
        }
    }

    /// <summary>Staff-only notes about the person; an empty text removes them.</summary>
    public void ChangeNotes(string notes) => Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();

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
