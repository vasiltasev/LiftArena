using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Tenancy.Domain;

/// <summary>
/// A place where the gym operates (#24). Schedules are stored in UTC and shown in the location's own time zone, so each
/// location carries an IANA zone (a chain could have a branch in another country). <see cref="MaxCapacity"/> feeds the
/// live occupancy ("~42 people now", Module 4).
/// </summary>
internal sealed class Location : Entity, ITenantScoped
{
    private readonly List<LocationHours> _hours = [];

    private Location(Guid gymId, string name, string timeZone)
    {
        GymId = gymId;
        Name = name;
        TimeZone = timeZone;
    }

    public Guid GymId { get; private set; }

    public string Name { get; private set; }

    public string? Address { get; private set; }

    public string? City { get; private set; }

    /// <summary>IANA zone, e.g. "Europe/Skopje".</summary>
    public string TimeZone { get; private set; }

    public int? MaxCapacity { get; private set; }

    /// <summary>
    /// Locations are deactivated, never deleted: check-ins, shifts and payments keep pointing at them, and history must
    /// still say where things happened.
    /// </summary>
    public bool IsActive { get; private set; }

    public IReadOnlyCollection<LocationHours> Hours => _hours.AsReadOnly();

    public static Location Open(Guid gymId, string name, string? address, string? city, string timeZone, int? maxCapacity) =>
        new(gymId, name.Trim(), timeZone)
        {
            Address = Clean(address),
            City = Clean(city),
            MaxCapacity = maxCapacity,
            IsActive = true,
        };

    public void Update(string? name, string? address, string? city, string? timeZone, int? maxCapacity, bool? isActive)
    {
        Name = name?.Trim() ?? Name;
        Address = address is null ? Address : Clean(address);
        City = city is null ? City : Clean(city);
        TimeZone = timeZone ?? TimeZone;
        MaxCapacity = maxCapacity is null ? MaxCapacity : maxCapacity == 0 ? null : maxCapacity;
        IsActive = isActive ?? IsActive;
    }

    public void Deactivate() => IsActive = false;

    /// <summary>Replaces the weekly hours; a day that isn't listed is closed.</summary>
    public void SetHours(IEnumerable<(Weekday Day, TimeOnly Opens, TimeOnly Closes)> hours)
    {
        _hours.Clear();
        foreach (var (day, opens, closes) in hours.OrderBy(h => h.Day))
        {
            _hours.Add(new LocationHours(Id, GymId, day, opens, closes));
        }
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>
/// Opening hours for one weekday, in the location's local time (stored local, not UTC, so they don't shift by an hour
/// when the clocks change). One interval per day for now; a day without a row is closed.
/// </summary>
internal sealed class LocationHours : Audited, ITenantScoped
{
    public LocationHours(Guid locationId, Guid gymId, Weekday dayOfWeek, TimeOnly opensTimeLocal, TimeOnly closesTimeLocal)
    {
        LocationId = locationId;
        GymId = gymId;
        DayOfWeek = dayOfWeek;
        OpensTimeLocal = opensTimeLocal;
        ClosesTimeLocal = closesTimeLocal;
    }

    public Guid LocationId { get; private set; }

    public Guid GymId { get; private set; }

    public Weekday DayOfWeek { get; private set; }

    public TimeOnly OpensTimeLocal { get; private set; }

    public TimeOnly ClosesTimeLocal { get; private set; }
}

/// <summary>Monday first, as weeks are counted in North Macedonia (and ISO 8601). Stored and sent as the name.</summary>
internal enum Weekday
{
    Monday,
    Tuesday,
    Wednesday,
    Thursday,
    Friday,
    Saturday,
    Sunday,
}
