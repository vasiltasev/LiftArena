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
