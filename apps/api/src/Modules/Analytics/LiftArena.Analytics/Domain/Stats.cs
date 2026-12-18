using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Analytics.Domain;

/// <summary>
/// One day of a gym's numbers (#189, read model): a gym-wide row (<see cref="LocationId"/> null) with members and money,
/// and one row per location with what happens there (check-ins, classes, appointments, product sales). Rebuilt from the
/// other modules by the hourly job, so dashboards never scan live tables.
/// </summary>
internal sealed class DailyGymStats : Entity, ITenantScoped
{
    public Guid GymId { get; init; }

    public Guid? LocationId { get; init; }

    public DateOnly Date { get; init; }

    public int ActiveMembers { get; init; }

    public int NewMembers { get; init; }

    public int Cancellations { get; init; }

    public Money Mrr { get; init; }

    public Money Revenue { get; init; }

    public Money ProductRevenue { get; init; }

    public int CheckIns { get; init; }

    public int ClassBookings { get; init; }

    public int ClassCapacity { get; init; }

    public int NoShows { get; init; }

    public int Appointments { get; init; }
}

/// <summary>Check-ins per location, day and local hour: the weekday × hour heatmap.</summary>
internal sealed class HourlyAttendance : Entity, ITenantScoped
{
    public Guid GymId { get; init; }

    public Guid LocationId { get; init; }

    public DateOnly Date { get; init; }

    public int Hour { get; init; }

    public int CheckIns { get; init; }
}

/// <summary>
/// One day's split of a number by a label (#189): revenue by Offer / Method / Mode (minor units), class fill by ClassType
/// (value = bookings, extra = capacity), Trainer utilization (value = classes taught, extra = appointment minutes).
/// </summary>
internal sealed class DailyBreakdown : Entity, ITenantScoped
{
    public Guid GymId { get; init; }

    public DateOnly Date { get; init; }

    public string Kind { get; init; } = "";

    public string Label { get; init; } = "";

    public long Value { get; init; }

    public long Extra { get; init; }
}
