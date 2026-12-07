using LiftArena.SharedKernel.Domain;

namespace LiftArena.Tenancy.Domain;

/// <summary>Error codes of the Tenancy module. The apps translate them (packages/shared translations).</summary>
internal static class TenancyErrors
{
    public static readonly Error GymNotFound =
        Error.NotFound("tenancy.gym_not_found", "No public gym with this address.");

    public const string SlugInvalid = "tenancy.slug_invalid";
}
