using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Tenancy.Domain;

/// <summary>
/// A staff member's details at this gym: how many semi-personal members a trainer takes on (#37), and the public part
/// members see when they choose a trainer or book an appointment (#121): bio, specialties, and whether members can book
/// them at all. The photo is the person's own profile photo (Identity), so there is one picture to keep up to date.
/// One row per staff member, created the first time something is changed (no row = the defaults).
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

    public string? Bio { get; private set; }

    /// <summary>Short tags such as "Strength", "Rehab"; stored as a Postgres text array.</summary>
    public List<string> Specialties { get; private set; } = [];

    /// <summary>Members can see and book this person (off: e.g. a trainer who only teaches classes for now).</summary>
    public bool IsBookable { get; private set; } = true;

    public static StaffProfile For(Guid gymId, Guid gymUserId) => new(gymId, gymUserId);

    public void SetMaxSemiPersonalClients(int max) => MaxSemiPersonalClients = max;

    public void SetPublicProfile(string? bio, IEnumerable<string> specialties, bool isBookable)
    {
        Bio = string.IsNullOrWhiteSpace(bio) ? null : bio.Trim();
        Specialties = [.. specialties.Select(s => s.Trim()).Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];
        IsBookable = isBookable;
    }
}
