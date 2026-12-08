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

    public static readonly Error LocationNotFound =
        Error.NotFound("tenancy.location_not_found", "No such location at this gym.");

    public const string SlugInvalid = "tenancy.slug_invalid";
    public const string TimeZoneInvalid = "tenancy.time_zone_invalid";
    public const string CapacityInvalid = "tenancy.capacity_invalid";
    public const string HoursInvalid = "tenancy.hours_invalid";
    public const string ColorInvalid = "tenancy.color_invalid";
    public const string FontInvalid = "tenancy.font_invalid";
}
