namespace LiftArena.SharedKernel.Tenancy;

/// <summary>
/// The gym the current request works in, and who the caller is there. Set by the tenant filter on
/// <c>/api/v1/gyms/{gymId}/...</c> after checking the caller belongs to that gym; empty everywhere else.
/// EF query filters and Postgres row-level security both read <see cref="GymId"/>.
/// </summary>
public interface ITenantContext
{
    Guid? GymId { get; }

    Guid? GymUserId { get; }

    IReadOnlySet<GymRole> Roles { get; }

    /// <summary>Locations a staff member is assigned to (Owners act everywhere).</summary>
    IReadOnlyCollection<Guid> LocationIds { get; }

    /// <summary>
    /// The gym is suspended, cancelled or its trial ended: data stays readable, changes are refused (except endpoints
    /// marked <c>AllowWhenGymReadOnly</c>, e.g. paying the subscription).
    /// </summary>
    bool GymIsReadOnly { get; }

    bool HasAnyRole(params GymRole[] roles) => roles.Any(Roles.Contains);

    /// <summary>Whether the caller's roles here include a permission (see <c>Authorization.Permissions</c>).</summary>
    bool HasPermission(string permission) => Authorization.RolePermissions.Has(Roles, permission);

    /// <summary>
    /// Location scope (#25): Owners act at every location of their gym; other staff only at their assigned ones.
    /// Combine with a permission: "may edit opening hours" + "at this location".
    /// </summary>
    bool CanActAt(Guid locationId) => Roles.Contains(GymRole.Owner) || LocationIds.Contains(locationId);
}

/// <summary>Scoped (one per request). Only the tenant filter changes it.</summary>
public sealed class TenantContext : ITenantContext
{
    private static readonly IReadOnlySet<GymRole> NoRoles = new HashSet<GymRole>();

    public Guid? GymId { get; private set; }

    public Guid? GymUserId { get; private set; }

    public IReadOnlySet<GymRole> Roles { get; private set; } = NoRoles;

    public IReadOnlyCollection<Guid> LocationIds { get; private set; } = [];

    public bool GymIsReadOnly { get; private set; }

    /// <summary>
    /// Background work on behalf of a person (e.g. cleaning up after an account deletion): the database treats this user
    /// as the current user for "own rows" policies. Requests use the signed-in user instead.
    /// </summary>
    public Guid? ActingUserId { get; private set; }

    public void ActAs(Guid userId) => ActingUserId = userId;

    /// <summary>Selects the gym before the caller's membership is known (needed to read that membership under RLS).</summary>
    public void SelectGym(Guid gymId)
    {
        Clear();
        GymId = gymId;
    }

    public void Resolve(Guid gymId, Guid gymUserId, IEnumerable<GymRole> roles, IEnumerable<Guid> locationIds, bool gymIsReadOnly = false)
    {
        GymId = gymId;
        GymUserId = gymUserId;
        Roles = roles.ToHashSet();
        LocationIds = locationIds.ToList();
        GymIsReadOnly = gymIsReadOnly;
    }

    public void Clear()
    {
        GymId = null;
        GymUserId = null;
        Roles = NoRoles;
        LocationIds = [];
        GymIsReadOnly = false;
    }
}
