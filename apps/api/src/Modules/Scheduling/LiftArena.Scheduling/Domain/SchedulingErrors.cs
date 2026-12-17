using LiftArena.SharedKernel.Domain;

namespace LiftArena.Scheduling.Domain;

/// <summary>Error codes of the Scheduling module. The apps translate them (packages/shared translations).</summary>
internal static class SchedulingErrors
{
    public static readonly Error SpaceNotFound = Error.NotFound("scheduling.space_not_found", "No such space at this gym.");

    public static readonly Error ClassTypeNotFound = Error.NotFound("scheduling.class_type_not_found", "No such class type at this gym.");

    public static readonly Error LocationNotFound = Error.NotFound("scheduling.location_not_found", "No such open location at this gym.");

    public static readonly Error StaffNotFound = Error.NotFound("scheduling.staff_not_found", "No such staff member at this gym.");

    public static readonly Error ServiceNotFound = Error.NotFound("scheduling.service_not_found", "No such appointment service at this gym.");

    public static readonly Error ScheduleNotFound = Error.NotFound("scheduling.schedule_not_found", "No such class schedule at this gym.");

    public static readonly Error SessionNotFound = Error.NotFound("scheduling.session_not_found", "No such class session at this gym.");

    public static readonly Error SessionClosed = Error.Conflict("scheduling.session_closed", "This session is cancelled or already over.");

    /// <summary>Another class uses the space then (the extension "at" says when).</summary>
    public static readonly Error SpaceTaken = Error.Conflict("scheduling.space_taken", "Another class uses this space at that time.");

    public static readonly Error BookingNotOpen = Error.Conflict("scheduling.booking_not_open", "Booking for this class isn't open yet.");

    public static readonly Error BookingClosed = Error.Conflict("scheduling.booking_closed", "Booking for this class has closed.");

    public static readonly Error BookingBlocked = Error.Conflict("scheduling.booking_blocked", "You can't book classes right now.");

    public static readonly Error AlreadyBooked = Error.Conflict("scheduling.already_booked", "You're already booked for this class.");

    public static readonly Error ClassFull = Error.Conflict("scheduling.class_full", "This class is full.");

    /// <summary>No plan covers this class now (the extension "reason" says why, as in check-in).</summary>
    public static readonly Error NotCovered = Error.Conflict("scheduling.not_covered", "None of your plans covers this class.");

    public static readonly Error BookingNotFound = Error.NotFound("scheduling.booking_not_found", "No such booking.");

    public static readonly Error BookingNotActive = Error.Conflict("scheduling.booking_not_active", "This booking is already cancelled or over.");

    public static readonly Error SpotsFree = Error.Conflict("scheduling.spots_free", "This class has free spots: book it instead.");

    public static readonly Error AlreadyWaiting = Error.Conflict("scheduling.already_waiting", "You're already on the waitlist for this class.");

    public static readonly Error WaitlistEntryNotFound = Error.NotFound("scheduling.waitlist_entry_not_found", "No such waitlist place.");

    public static readonly Error AttendanceNotOpen = Error.Conflict("scheduling.attendance_not_open", "Attendance can be marked from 30 minutes before the class until a day after it.");

    public static readonly Error RestrictionNotFound = Error.NotFound("scheduling.restriction_not_found", "No such booking block.");

    public static readonly Error ProviderNotFound = Error.NotFound("scheduling.provider_not_found", "This person doesn't offer that service here.");

    public static readonly Error SlotUnavailable = Error.Conflict("scheduling.slot_unavailable", "That time isn't free any more. Pick another one.");

    public static readonly Error AppointmentNotFound = Error.NotFound("scheduling.appointment_not_found", "No such appointment.");

    public static readonly Error SeriesNotFound = Error.NotFound("scheduling.series_not_found", "No such appointment series.");

    /// <summary>None of the dates of a series could be booked (the extension "skipped" says why).</summary>
    public static readonly Error SeriesNothingBooked = Error.Conflict("scheduling.series_nothing_booked", "None of these dates could be booked.");

    public static readonly Error AppointmentNotActive = Error.Conflict("scheduling.appointment_not_active", "This appointment is already answered, cancelled or over.");

    public static readonly Error AppointmentNotStarted = Error.Conflict("scheduling.appointment_not_started", "An appointment can be marked as held or missed only after it starts.");

    public static readonly Error OwnAppointment = Error.Conflict("scheduling.own_appointment", "You can't book an appointment with yourself.");

    public const string SlotRangeInvalid = "scheduling.slot_range_invalid";

    public static readonly Error FacilityNotFound = Error.NotFound("scheduling.facility_not_found", "No such bookable facility at this gym.");

    public static readonly Error SlotFull = Error.Conflict("scheduling.slot_full", "This time is full. Pick another one.");

    public static readonly Error AlreadyBookedSlot = Error.Conflict("scheduling.already_booked_slot", "You already have a place at this time.");

    public static readonly Error FacilityBookingNotFound = Error.NotFound("scheduling.facility_booking_not_found", "No such facility booking.");

    public static readonly Error ImageInvalid = Error.Validation("scheduling.image_invalid", "Upload a PNG, JPEG or WebP image.");

    public static readonly Error ImageTooLarge = Error.Validation("scheduling.image_too_large", "The image is too large.");

    // Field codes (validation "errors").
    public const string CapacityInvalid = "scheduling.capacity_invalid";
    public const string DurationInvalid = "scheduling.duration_invalid";
    public const string ColorInvalid = "scheduling.color_invalid";
    public const string MinParticipantsInvalid = "scheduling.min_participants_invalid";
    public const string ServiceNotClass = "scheduling.service_not_class";
    public const string ServiceNotFacility = "scheduling.service_not_facility";
    public const string SlotMinutesInvalid = "scheduling.slot_minutes_invalid";
    public const string SlotCapacityInvalid = "scheduling.slot_capacity_invalid";
    public const string ServiceNotAppointment = "scheduling.service_not_appointment";
    public const string AvailabilityTimeInvalid = "scheduling.availability_time_invalid";
    public const string AvailabilityDatesInvalid = "scheduling.availability_dates_invalid";
    public const string AvailabilityOverlap = "scheduling.availability_overlap";
    public const string AvailabilityLocationInvalid = "scheduling.availability_location_invalid";
    public const string AvailabilityTooMany = "scheduling.availability_too_many";
    public const string DaysInvalid = "scheduling.days_invalid";
    public const string RangeInvalid = "scheduling.range_invalid";
    public const string SessionInPast = "scheduling.session_in_past";
    public const string ClassTypeInvalid = "scheduling.class_type_invalid";
    public const string SpaceInvalid = "scheduling.space_invalid";
    public const string CapacityOverSpace = "scheduling.capacity_over_space";
    public const string CapacityBelowBooked = "scheduling.capacity_below_booked";
    public const string TrainerInvalid = "scheduling.trainer_invalid";
}
