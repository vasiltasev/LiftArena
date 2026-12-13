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
}
