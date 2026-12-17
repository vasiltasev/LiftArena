using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Scheduling.Domain;

/// <summary>
/// "Every Tuesday 7:00 for 8 weeks" (#188). The series holds what was asked; the appointments themselves are ordinary
/// rows linked by <see cref="Appointment.SeriesId"/>: each is checked against the provider's free slots and the exclusion
/// constraint, each counts one use, and each can be cancelled alone. A provider who must approve does it once for all.
/// </summary>
internal sealed class AppointmentSeries : Entity, ITenantScoped
{
    private AppointmentSeries(Guid gymId, Guid serviceId, Guid providerGymUserId, Guid memberGymUserId)
    {
        GymId = gymId;
        ServiceId = serviceId;
        ProviderGymUserId = providerGymUserId;
        MemberGymUserId = memberGymUserId;
    }

    public Guid GymId { get; private set; }

    public Guid ServiceId { get; private set; }

    public Guid ProviderGymUserId { get; private set; }

    public Guid MemberGymUserId { get; private set; }

    /// <summary>How many dates the member asked for (some may have been skipped).</summary>
    public int Requested { get; private set; }

    public static AppointmentSeries Create(Guid gymId, Guid serviceId, Guid provider, Guid member, int requested) =>
        new(gymId, serviceId, provider, member) { Requested = requested };
}
