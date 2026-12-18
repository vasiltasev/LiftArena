using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Tenancy.Domain;

/// <summary>
/// A place where the gym operates (#24). Schedules are stored in UTC and shown in the location's own time zone, so each
/// location carries an IANA zone (a chain could have a branch in another country). <see cref="MaxCapacity"/> feeds the
/// live occupancy ("~42 people now", Module 4).
/// </summary>
internal sealed class Location : Entity, ITenantScoped, IVersioned
{
    private readonly List<LocationHours> _hours = [];

    private Location(Guid gymId, string name, string timeZone)
    {
        GymId = gymId;
        Name = name;
        TimeZone = timeZone;
    }

    /// <summary>Postgres xmin: the ETag of a location, so two people editing it at once can't overwrite each other.</summary>
    public uint Version { get; private set; }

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

    /// <summary>
    /// Replaces the weekly hours; a day without intervals is closed. Refused when two intervals overlap (also across
    /// midnight, e.g. Friday 18:00–02:00 and Saturday 01:00–...) or a day has more than <see cref="OpeningHours.MaxIntervalsPerDay"/>.
    /// </summary>
    public Result SetHours(IReadOnlyCollection<OpeningInterval> hours)
    {
        if (OpeningHours.Check(hours) is { } error)
        {
            return error;
        }

        _hours.Clear();
        foreach (var interval in hours.OrderBy(h => h.Day).ThenBy(h => h.Opens))
        {
            _hours.Add(new LocationHours(Id, GymId, interval.Day, interval.Opens, interval.Closes));
        }

        return Result.Success();
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>
/// One opening interval on a weekday, in the location's local time (stored local, not UTC, so it doesn't shift by an
/// hour when the clocks change). A day can have several (split hours: 07–12 and 16–22) and a day without rows is
/// closed. A closing time at or before the opening time means the next day: 18:00–02:00 closes at 2 at night, and
/// 00:00–00:00 is open all day (so 24/7 is seven such rows). See <see cref="OpeningHours"/>.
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

internal sealed record OpeningInterval(Weekday Day, TimeOnly Opens, TimeOnly Closes)
{
    /// <summary>Closing at or before opening = the next day; equal times = a full 24 hours.</summary>
    public bool EndsNextDay => Closes <= Opens;

    public TimeSpan Length => EndsNextDay ? TimeSpan.FromDays(1) - (Opens - Closes) : Closes - Opens;
}

/// <summary>
/// The rules for a week of opening hours, in the domain instead of a database CHECK: "closes after opens" stopped being
/// true once intervals may run past midnight, and "no overlap" needs the whole week (Sunday night runs into Monday).
/// </summary>
internal static class OpeningHours
{
    public const int MaxIntervalsPerDay = 4;
    private static readonly TimeSpan Week = TimeSpan.FromDays(7);

    public static Error? Check(IReadOnlyCollection<OpeningInterval> hours)
    {
        if (hours.GroupBy(h => h.Day).Any(day => day.Count() > MaxIntervalsPerDay))
        {
            return TenancyErrors.HoursTooManyIntervals;
        }

        // Each interval as [start, end) in time since Monday 00:00. One that runs past Sunday midnight wraps into
        // Monday: it is compared a second time, shifted back by one week. (An interval never overlaps its own shifted
        // copy: it is at most 24 hours long.)
        var spans = hours
            .Select(h => (Start: TimeSpan.FromDays((int)h.Day) + h.Opens.ToTimeSpan(), h.Length))
            .Select(h => (h.Start, End: h.Start + h.Length))
            .ToList();
        var all = spans.Concat(spans.Where(s => s.End > Week).Select(s => (Start: s.Start - Week, End: s.End - Week))).ToList();

        for (var i = 0; i < all.Count; i++)
        {
            for (var j = i + 1; j < all.Count; j++)
            {
                if (all[i].Start < all[j].End && all[j].Start < all[i].End)
                {
                    return TenancyErrors.HoursOverlap;
                }
            }
        }

        return null;
    }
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
