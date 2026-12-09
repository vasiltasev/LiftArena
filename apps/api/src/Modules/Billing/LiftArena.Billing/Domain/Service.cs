using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Billing.Domain;

/// <summary>
/// The behaviours LiftArena knows (ADR 0003). Gyms create as many services of each kind as they like ("Group classes"
/// and "Reformer pilates" are both <see cref="Class"/>); the kind decides how other modules treat the service.
/// </summary>
internal enum ServiceKind
{
    /// <summary>Scanning in at the entrance (check-in).</summary>
    Access,

    /// <summary>Scheduled sessions with capacity, booking and a waitlist.</summary>
    Class,

    /// <summary>A trainer chosen at purchase; come any time during their hours (no booking).</summary>
    SemiPersonal,

    /// <summary>1:1 with a provider at a booked time (personal training, massage, physio).</summary>
    Appointment,

    /// <summary>A space with limited capacity: booked slots or walk-in (sauna, court).</summary>
    Facility,
}

/// <summary>
/// Something a gym provides (#30). Offers package services with limits (<see cref="PlanEntitlement"/>). The kind
/// can't change after creation: offers and, later, bookings and check-ins depend on it. Archived, never deleted.
/// </summary>
internal sealed class Service : Entity, ITenantScoped
{
    public const int DefaultAppointmentMinutes = 60;

    private Service(Guid gymId, string name, ServiceKind kind)
    {
        GymId = gymId;
        Name = name;
        Kind = kind;
    }

    public Guid GymId { get; private set; }

    public string Name { get; private set; }

    public ServiceKind Kind { get; private set; }

    public string? Description { get; private set; }

    /// <summary>Appointment only: the provider confirms each request (e.g. personal training) or it's booked at once.</summary>
    public bool RequiresApproval { get; private set; }

    /// <summary>Appointment only: length of one appointment.</summary>
    public int? DurationMinutes { get; private set; }

    /// <summary>Facility only: members book time slots (true) or just walk in (false).</summary>
    public bool RequiresBooking { get; private set; }

    public bool IsActive { get; private set; } = true;

    public static Service Create(Guid gymId, string name, ServiceKind kind, string? description, bool requiresApproval, int? durationMinutes, bool requiresBooking)
    {
        var service = new Service(gymId, name.Trim(), kind);
        service.Change(name, description, requiresApproval, durationMinutes, requiresBooking);
        return service;
    }

    /// <summary>Settings that don't belong to the kind are ignored, so a Class can never "require approval".</summary>
    public void Change(string name, string? description, bool requiresApproval, int? durationMinutes, bool requiresBooking)
    {
        Name = name.Trim();
        Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        RequiresApproval = Kind == ServiceKind.Appointment && requiresApproval;
        DurationMinutes = Kind == ServiceKind.Appointment ? durationMinutes ?? DefaultAppointmentMinutes : null;
        RequiresBooking = Kind == ServiceKind.Facility && requiresBooking;
    }

    public void Archive() => IsActive = false;

    public void Restore() => IsActive = true;
}
