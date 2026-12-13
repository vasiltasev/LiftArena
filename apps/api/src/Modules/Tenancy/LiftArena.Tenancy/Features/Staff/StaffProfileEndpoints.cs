using FluentValidation;
using LiftArena.Identity.Contracts;
using LiftArena.SharedKernel.Authorization;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.SharedKernel.Web;
using LiftArena.Tenancy.Domain;
using LiftArena.Tenancy.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Tenancy.Features.Staff;

/// <param name="PhotoUrl">The person's own profile photo (short-lived link), or null.</param>
/// <param name="IsBookable">Members can see and book this person.</param>
internal sealed record StaffProfileResponse(
    Guid GymUserId, string FirstName, string LastName, Uri? PhotoUrl, string? Bio, IReadOnlyList<string> Specialties, bool IsBookable,
    int MaxSemiPersonalClients, IReadOnlyList<GymRole> Roles, IReadOnlyList<Guid> LocationIds);

internal sealed record SetStaffPublicProfileRequest(string? Bio, IReadOnlyList<string> Specialties, bool IsBookable);

internal sealed class SetStaffPublicProfileValidator : AbstractValidator<SetStaffPublicProfileRequest>
{
    public SetStaffPublicProfileValidator()
    {
        RuleFor(r => r.Bio).MaximumLength(1000).WithErrorCode("common.too_long");
        RuleFor(r => r.Specialties).NotNull().WithErrorCode("common.required")
            .Must(list => list is null || (list.Count <= 10 && list.All(s => s is not null && s.Trim().Length <= 40)))
            .WithErrorCode(TenancyErrors.SpecialtiesInvalid);
    }
}

/// <summary>
/// A staff member's public profile (#121): bio, specialties, bookable on / off. Everyone at the gym reads it (members
/// choose a trainer and book appointments from it); the person edits their own, Owners and Managers anyone's. The photo
/// is the person's account photo, changed on their account page.
/// </summary>
internal static class StaffProfileEndpoints
{
    public static void Map(RouteGroupBuilder gym)
    {
        var staff = gym.MapGroup("/staff").WithTags("Staff");

        staff.MapGet("/{gymUserId:guid}/profile", GetAsync).WithName("GetStaffProfile")
            .WithSummary("A staff member's public profile").RequirePermission(Permissions.ScheduleRead)
            .ProducesProblem(StatusCodes.Status404NotFound);

        // Every staff member may call it; the handler lets them change only their own unless they may edit staff profiles.
        staff.MapPut("/{gymUserId:guid}/profile", SetAsync).WithName("SetStaffProfile")
            .WithSummary("Change a staff member's bio, specialties and whether members can book them (self, Owner, Manager)")
            .WithValidation<SetStaffPublicProfileRequest>().RequirePermission(Permissions.GymRead)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    /// <summary>One's own staff details, or anyone's with <see cref="Permissions.StaffEditProfile"/>.</summary>
    public static bool MayEdit(ITenantContext tenant, Guid gymUserId) =>
        tenant.GymUserId == gymUserId || tenant.HasPermission(Permissions.StaffEditProfile);

    private static async Task<Results<Ok<StaffProfileResponse>, ProblemHttpResult>> GetAsync(
        Guid gymUserId, TenancyDbContext db, IIdentityApi identity, CancellationToken cancellationToken)
    {
        if (await LoadAsync(db, gymUserId, cancellationToken) is not { } member)
        {
            return TenancyErrors.StaffNotFound.ToProblem();
        }

        var profile = await db.StaffProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.GymUserId == gymUserId, cancellationToken);
        return TypedResults.Ok(await ToResponseAsync(member, profile, identity, cancellationToken));
    }

    private static async Task<Results<Ok<StaffProfileResponse>, ProblemHttpResult>> SetAsync(
        Guid gymUserId, SetStaffPublicProfileRequest request, ITenantContext tenant, TenancyDbContext db, IIdentityApi identity,
        CancellationToken cancellationToken)
    {
        if (await LoadAsync(db, gymUserId, cancellationToken) is not { } member)
        {
            return TenancyErrors.StaffNotFound.ToProblem();
        }

        if (!MayEdit(tenant, gymUserId))
        {
            return AccessErrors.Forbidden.ToProblem();
        }

        var profile = await db.StaffProfiles.FirstOrDefaultAsync(p => p.GymUserId == gymUserId, cancellationToken);
        if (profile is null)
        {
            profile = StaffProfile.For(member.GymId, member.Id);
            db.StaffProfiles.Add(profile);
        }

        profile.SetPublicProfile(request.Bio, request.Specialties, request.IsBookable);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await ToResponseAsync(member, profile, identity, cancellationToken));
    }

    private static Task<GymUser?> LoadAsync(TenancyDbContext db, Guid gymUserId, CancellationToken cancellationToken) =>
        db.GymUsers.AsNoTracking().Include(g => g.Roles).Include(g => g.Locations)
            .FirstOrDefaultAsync(g => g.Id == gymUserId && g.Status != GymUserStatus.Left && g.Roles.Any(r => r.Role != GymRole.Member), cancellationToken);

    private static async Task<StaffProfileResponse> ToResponseAsync(GymUser member, StaffProfile? profile, IIdentityApi identity, CancellationToken cancellationToken)
    {
        var person = await identity.GetProfileAsync(member.UserId, cancellationToken);
        return new StaffProfileResponse(
            member.Id, person?.FirstName ?? "", person?.LastName ?? "", person?.PhotoUrl, profile?.Bio, profile?.Specialties ?? [],
            profile?.IsBookable ?? true, profile?.MaxSemiPersonalClients ?? StaffProfile.DefaultMaxSemiPersonalClients,
            [.. member.Roles.Select(r => r.Role).Order()], [.. member.Locations.Select(l => l.LocationId)]);
    }
}
