using LiftArena.Billing.Contracts;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Scheduling.Domain;

/// <param name="ServiceId">A Facility service when the space is one (sauna, court); null for rooms used by classes.</param>
/// <param name="SlotMinutes">Bookable facilities only: length of one slot.</param>
/// <param name="SlotCapacity">Bookable facilities only: people per slot (at most the space's capacity).</param>
internal sealed record SpaceSettings(string Name, int Capacity, Guid? ServiceId, int? SlotMinutes, int? SlotCapacity);

/// <summary>
/// A room or area inside a location (#120, CLAUDE.md Module 3): "Studio A", "Main floor", "Sauna". Classes are held in a
/// space (two classes never share one at the same time, #122) and take their default size from it; a facility space is
/// tied to its Facility service and, when that service is booked in slots, says how long a slot is and how many fit.
/// Archived, never deleted: schedules and bookings will point at it.
/// </summary>
internal sealed class Space : Entity, ITenantScoped
{
    private Space(Guid gymId, Guid locationId, string name)
    {
        GymId = gymId;
        LocationId = locationId;
        Name = name;
    }

    public Guid GymId { get; private set; }

    public Guid LocationId { get; private set; }

    public string Name { get; private set; }

    public int Capacity { get; private set; }

    public Guid? ServiceId { get; private set; }

    public int? SlotMinutes { get; private set; }

    public int? SlotCapacity { get; private set; }

    public bool IsActive { get; private set; } = true;

    public static Space Create(Guid gymId, Guid locationId, SpaceSettings settings, ServiceInfo? service)
    {
        var space = new Space(gymId, locationId, settings.Name.Trim());
        space.Change(settings, service);
        return space;
    }

    /// <summary>Slot settings are kept only for a facility booked in slots; anything else ignores them.</summary>
    public void Change(SpaceSettings settings, ServiceInfo? service)
    {
        Name = settings.Name.Trim();
        Capacity = settings.Capacity;
        ServiceId = settings.ServiceId;
        var slots = service is { RequiresBooking: true };
        SlotMinutes = slots ? settings.SlotMinutes : null;
        SlotCapacity = slots ? settings.SlotCapacity : null;
    }

    public void Archive() => IsActive = false;

    public void Restore() => IsActive = true;
}

/// <summary>The checks that need the space's service (the rest are in the request validators).</summary>
internal static class SpaceRules
{
    /// <returns>The field and error code of the first problem, or null.</returns>
    public static (string Field, string Code)? Check(SpaceSettings settings, ServiceInfo? service)
    {
        if (settings.ServiceId is null)
        {
            return null;
        }

        if (service is not { IsActive: true, Kind: "Facility" })
        {
            return ("serviceId", SchedulingErrors.ServiceNotFacility);
        }

        if (!service.RequiresBooking)
        {
            return null; // walk-in: no slots
        }

        if (settings.SlotMinutes is not (>= 5 and <= 480))
        {
            return ("slotMinutes", SchedulingErrors.SlotMinutesInvalid);
        }

        return settings.SlotCapacity is { } perSlot && perSlot >= 1 && perSlot <= settings.Capacity
            ? null
            : ("slotCapacity", SchedulingErrors.SlotCapacityInvalid);
    }
}
