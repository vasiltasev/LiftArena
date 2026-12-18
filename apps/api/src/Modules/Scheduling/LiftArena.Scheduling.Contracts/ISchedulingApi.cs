namespace LiftArena.Scheduling.Contracts;

/// <summary>What other modules may ask Scheduling. They never read Scheduling's tables directly.</summary>
public interface ISchedulingApi
{
    /// <summary>Analytics (#189): classes and appointments that started in [start, end), per location, class type and trainer.</summary>
    Task<SchedulingDayStats> GetDayStatsAsync(DateTimeOffset start, DateTimeOffset end, CancellationToken cancellationToken);

    /// <summary>Announcements (#187): which of these people came to a class of one of these types since then.</summary>
    Task<IReadOnlyList<Guid>> AttendedClassTypesAsync(IReadOnlyCollection<Guid> gymUserIds, IReadOnlyCollection<Guid> classTypeIds, DateTimeOffset since, CancellationToken cancellationToken);

    /// <summary>
    /// Whether an active class type or space uses this service (Billing asks before archiving it: a class type without
    /// its service couldn't say which allowance a booking spends). Inside the gym's request.
    /// </summary>
    Task<bool> IsServiceInUseAsync(Guid serviceId, CancellationToken cancellationToken);

    /// <summary>
    /// The daily job (#122): for every gym, creates the class sessions of the next 4 weeks that don't exist yet. Safe to
    /// run any number of times. A clash in a space skips only that session (and is logged).
    /// </summary>
    Task CreateUpcomingSessionsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The attendance job (#125): for every gym, finished classes are completed, bookings nobody marked become no-shows,
    /// and the no-show rule may block those people from booking for a while.
    /// </summary>
    Task CloseFinishedSessionsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Minimum group size (#49): classes reaching <c>MinGroupDecisionHours</c> before their start are checked once; too
    /// few booked and nobody chose "run anyway" → cancelled, everyone refunded, waitlist cleared. Safe to run repeatedly.
    /// </summary>
    Task CheckMinimumGroupSizesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Appointment requests nobody answered by their deadline (#126) expire and the use goes back to the member's plan.
    /// Safe to run repeatedly.
    /// </summary>
    Task ExpireAppointmentRequestsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The door of a facility booked in slots (#127): uses this person's booking of the service at the location that
    /// starts within 15 minutes or is running now, marking it attended. False when there's none. Already paid at booking.
    /// </summary>
    /// <summary>
    /// Work delivered per staff member between two instants (#131 timesheets): classes taught that took place
    /// (Completed) and appointments held (Completed), optionally at one location. Current gym from the request.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, DeliveredWork>> GetDeliveredWorkAsync(DateTimeOffset from, DateTimeOffset to, Guid? locationId, CancellationToken cancellationToken);

    /// <summary>
    /// What a class session or an appointment is, for messages about it (#164): its name ("Spin", "Personal training"),
    /// start and location. Null when it doesn't exist at the current gym.
    /// </summary>
    Task<ActivitySummary?> GetActivityAsync(Guid classSessionOrAppointmentId, CancellationToken cancellationToken);

    /// <summary>
    /// Reminders (#167): booked classes and confirmed appointments starting within the next 2 hours get one reminder
    /// each. Runs every few minutes; safe to run repeatedly.
    /// </summary>
    Task SendRemindersAsync(CancellationToken cancellationToken);

    Task<bool> UseFacilityBookingAsync(Guid gymUserId, Guid serviceId, Guid locationId, DateTimeOffset at, CancellationToken cancellationToken);
}

public sealed record DeliveredWork(int Classes, int Appointments);

public sealed record ActivitySummary(string Name, DateTimeOffset StartsAt, Guid LocationId);

/// <param name="Bookings">Bookings that weren't cancelled (attended, no-show or still booked).</param>
public sealed record LocationClassStats(Guid LocationId, int Bookings, int Capacity, int NoShows, int Appointments);

public sealed record ClassTypeStats(string Name, int Bookings, int Capacity);

/// <param name="AppointmentMinutes">Minutes of held or booked appointments (trainer utilization).</param>
public sealed record TrainerStats(Guid TrainerGymUserId, int Classes, int AppointmentMinutes);

public sealed record SchedulingDayStats(IReadOnlyList<LocationClassStats> Locations, IReadOnlyList<ClassTypeStats> ClassTypes, IReadOnlyList<TrainerStats> Trainers);
