using LiftArena.SharedKernel.Domain;

namespace LiftArena.Tenancy.Domain;

/// <summary>Error codes of the Tenancy module. The apps translate them (packages/shared translations).</summary>
internal static class TenancyErrors
{
    public static readonly Error GymNotFound =
        Error.NotFound("tenancy.gym_not_found", "No public gym with this address.");

    /// <summary>
    /// Same code as <see cref="GymNotFound"/> on purpose: "not a member here" must look exactly like "no such gym",
    /// so nobody can probe which gym IDs exist (docs/api-design.md, 404 for other gyms' data).
    /// </summary>
    public static readonly Error GymNotAvailable =
        Error.NotFound("tenancy.gym_not_found", "Gym not found, or you are not part of it.");

    /// <summary>The caller is part of the gym but suspended there (403, so the app can explain instead of "not found").</summary>
    public static readonly Error MembershipSuspended =
        Error.Forbidden("tenancy.membership_suspended", "Your access to this gym is suspended. Contact the gym.");

    /// <summary>Suspended, cancelled or trial ended: reading works, changes don't.</summary>
    public static readonly Error GymReadOnly =
        Error.Forbidden("tenancy.gym_read_only", "This gym is read-only until its subscription is active again.");

    public static readonly Error HoursOverlap =
        Error.Validation("tenancy.hours_overlap", "Two opening intervals overlap.");

    public static readonly Error HoursTooManyIntervals =
        Error.Validation("tenancy.hours_too_many_intervals", "At most 4 opening intervals per day.");

    public static readonly Error LocationNotFound =
        Error.NotFound("tenancy.location_not_found", "No such location at this gym.");

    public static readonly Error SlugTaken =
        Error.Conflict("tenancy.slug_taken", "Another gym already uses this address.");

    public static readonly Error TooManyTrialGyms =
        Error.Conflict("tenancy.too_many_trial_gyms", "You already have the most gyms allowed on a free trial.");

    public static readonly Error ImageInvalid =
        Error.Validation("tenancy.image_invalid", "Upload a PNG, JPEG or WebP image first.");

    public static readonly Error ImageTooLarge =
        Error.Validation("tenancy.image_too_large", "This image is too large.");

    public const string SlugInvalid = "tenancy.slug_invalid";
    public const string TimeZoneInvalid = "tenancy.time_zone_invalid";
    public const string CapacityInvalid = "tenancy.capacity_invalid";
    public const string HoursInvalid = "tenancy.hours_invalid";
    public const string ColorInvalid = "tenancy.color_invalid";
    public const string FontInvalid = "tenancy.font_invalid";
    public const string SlugReserved = "tenancy.slug_reserved";
    public const string LanguageInvalid = "tenancy.language_invalid";
    public const string SettingInvalid = "tenancy.setting_invalid";
}
