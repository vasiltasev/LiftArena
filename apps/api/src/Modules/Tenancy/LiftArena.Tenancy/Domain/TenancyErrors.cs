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

    public static readonly Error InvitationInvalid =
        Error.NotFound("tenancy.invitation_invalid", "This invitation link is invalid, was replaced by a newer one, or was cancelled.");

    public static readonly Error InvitationExpired =
        Error.Conflict("tenancy.invitation_expired", "This invitation has expired. Ask the gym to send a new one.");

    public static readonly Error InvitationUsed =
        Error.Conflict("tenancy.invitation_used", "This invitation was already accepted.");

    /// <summary>Signed in with another account than the one invited (the invitation names an email address).</summary>
    public static readonly Error InvitationOtherEmail =
        Error.Forbidden("tenancy.invitation_other_email", "This invitation is for another email address. Sign in with that address.");

    /// <summary>"Create an account" chosen, but the invited address already has one: sign in instead.</summary>
    public static readonly Error InvitationAccountExists =
        Error.Conflict("tenancy.invitation_account_exists", "This email already has an account. Sign in to accept the invitation.");

    public static readonly Error AlreadyStaff =
        Error.Conflict("tenancy.already_staff", "This person is already on the staff with this role.");

    public static readonly Error InvitationNotFound =
        Error.NotFound("tenancy.invitation_not_found", "No such open invitation at this gym.");

    public static readonly Error StaffNotFound =
        Error.NotFound("tenancy.staff_not_found", "No such staff member at this gym.");

    /// <summary>Every gym keeps at least one active Owner.</summary>
    public static readonly Error LastOwner =
        Error.Conflict("tenancy.last_owner", "The gym needs at least one owner.");

    /// <summary>A Manager tried something only the Owner may do (invite a Manager, act outside their locations, remove a manager).</summary>
    public static readonly Error StaffActionNotAllowed =
        Error.Forbidden("tenancy.staff_action_not_allowed", "You can't do this for this role or these locations.");

    /// <summary>Joining as a member needs an emergency contact in the profile; the app asks for it and tries again.</summary>
    public static readonly Error EmergencyContactRequired =
        Error.Conflict("tenancy.emergency_contact_required", "Add an emergency contact to your profile to join a gym.");

    public static readonly Error MemberNotFound = Error.NotFound("tenancy.member_not_found", "No such member at this gym.");

    /// <summary>Suspending from the member list is for members only; staff are handled on the Staff page.</summary>
    public static readonly Error MemberIsStaff =
        Error.Conflict("tenancy.member_is_staff", "This person is on the staff. Manage them on the Staff page.");

    public const string MemberStatusInvalid = "tenancy.member_status_invalid";
    public const string RoleInvalid = "tenancy.role_invalid";
    public const string LocationsRequired = "tenancy.locations_required";
    public const string LocationInvalid = "tenancy.location_invalid";

    public const string SlugInvalid = "tenancy.slug_invalid";
    public const string TimeZoneInvalid = "tenancy.time_zone_invalid";
    public const string CapacityInvalid = "tenancy.capacity_invalid";
    public const string HoursInvalid = "tenancy.hours_invalid";
    public const string ColorInvalid = "tenancy.color_invalid";
    public const string FontInvalid = "tenancy.font_invalid";
    public const string SlugReserved = "tenancy.slug_reserved";
    public const string LanguageInvalid = "tenancy.language_invalid";
    public const string SettingInvalid = "tenancy.setting_invalid";

    /// <summary>The LiftArena plan's location limit is reached (#38): the apps suggest upgrading.</summary>
    public static readonly Error PlanLimitLocations =
        Error.Conflict("tenancy.plan_limit_locations", "Your LiftArena plan doesn't include more locations. Upgrade the plan to add one.");

    /// <summary>The LiftArena plan's active member limit is reached: new members can't join until the gym upgrades.</summary>
    public static readonly Error PlanLimitMembers =
        Error.Conflict("tenancy.plan_limit_members", "This gym can't take new members right now. Please ask at the reception.");

    public const string MaxClientsInvalid = "tenancy.max_clients_invalid";

    /// <summary>At most 10 specialties of up to 40 characters each.</summary>
    public const string SpecialtiesInvalid = "tenancy.specialties_invalid";
}
