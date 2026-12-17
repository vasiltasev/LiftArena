using FluentValidation;
using LiftArena.Identity.Contracts;
using LiftArena.SharedKernel.Auditing;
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

/// <param name="Roles">All roles here, Member included (a trainer who also trains here).</param>
/// <param name="MaxSemiPersonalClients">Trainers: semi-personal members at a time (#37).</param>
internal sealed record StaffMemberResponse(
    Guid GymUserId, Guid UserId, string FirstName, string LastName, string Email, string Status,
    IReadOnlyList<GymRole> Roles, IReadOnlyList<Guid> LocationIds, int MaxSemiPersonalClients);

internal sealed record SetStaffProfileRequest(int MaxSemiPersonalClients);

internal sealed class SetStaffProfileValidator : AbstractValidator<SetStaffProfileRequest>
{
    public SetStaffProfileValidator() =>
        RuleFor(r => r.MaxSemiPersonalClients).InclusiveBetween(0, 200).WithErrorCode(TenancyErrors.MaxClientsInvalid);
}

/// <summary>The staff roles to have (Member, if they have it, is kept). At least one: removing everyone is DELETE.</summary>
internal sealed record SetStaffRolesRequest(IReadOnlyList<GymRole> Roles);

internal sealed record SetStaffLocationsRequest(IReadOnlyList<Guid> LocationIds);

internal sealed class SetStaffRolesValidator : AbstractValidator<SetStaffRolesRequest>
{
    public SetStaffRolesValidator() =>
        RuleFor(r => r.Roles).NotEmpty().WithErrorCode("common.required")
            .Must(roles => roles.All(StaffInvitation.StaffRoles.Contains)).WithErrorCode(TenancyErrors.RoleInvalid);
}

internal sealed class SetStaffLocationsValidator : AbstractValidator<SetStaffLocationsRequest>
{
    public SetStaffLocationsValidator() => RuleFor(r => r.LocationIds).NotNull().WithErrorCode("common.required");
}

/// <summary>
/// The staff list and changes to it (#26). Owners and Managers see the list; only the Owner changes roles and
/// locations (so a Manager can't promote themselves); Owners and Managers remove people, within <see cref="StaffRules"/>.
/// Saving through TenancyDbContext drops the gym's access cache, so changes apply on the person's next request.
/// </summary>
internal static class StaffEndpoints
{
    public static void Map(RouteGroupBuilder gym)
    {
        var staff = gym.MapGroup("/staff").WithTags("Staff");

        staff.MapGet("/", ListAsync).WithName("GetStaff").WithSummary("Everyone on the staff, with roles and locations")
            .RequirePermission(Permissions.StaffRead);

        staff.MapPut("/{gymUserId:guid}/roles", SetRolesAsync).WithName("SetStaffRoles").WithSummary("Replace someone's staff roles")
            .WithValidation<SetStaffRolesRequest>().RequirePermission(Permissions.StaffAssignRoles)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        staff.MapPut("/{gymUserId:guid}/locations", SetLocationsAsync).WithName("SetStaffLocations").WithSummary("Replace where someone works")
            .WithValidation<SetStaffLocationsRequest>().RequirePermission(Permissions.StaffAssignRoles)
            .ProducesProblem(StatusCodes.Status404NotFound);

        staff.MapPut("/{gymUserId:guid}/client-limit", SetProfileAsync).WithName("SetStaffClientLimit")
            .WithSummary("A trainer's limit of semi-personal members (#37)").WithValidation<SetStaffProfileRequest>()
            .RequirePermission(Permissions.StaffEditProfile).ProducesProblem(StatusCodes.Status404NotFound);

        staff.MapDelete("/{gymUserId:guid}", RemoveAsync).WithName("RemoveStaffMember")
            .WithSummary("Remove someone from the staff (a member stays a member)").RequirePermission(Permissions.StaffRemove)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static IQueryable<GymUser> StaffQuery(TenancyDbContext db) =>
        db.GymUsers.Include(g => g.Roles).Include(g => g.Locations)
            .Where(g => g.Status != GymUserStatus.Left && g.Roles.Any(r => r.Role != GymRole.Member));

    private static async Task<Ok<List<StaffMemberResponse>>> ListAsync(TenancyDbContext db, IIdentityApi identity, CancellationToken cancellationToken)
    {
        var staff = await StaffQuery(db).AsNoTracking().ToListAsync(cancellationToken);
        var contacts = (await identity.GetContactsAsync([.. staff.Select(s => s.UserId)], cancellationToken)).ToDictionary(c => c.UserId);
        var limits = await db.StaffProfiles.AsNoTracking().ToDictionaryAsync(p => p.GymUserId, p => p.MaxSemiPersonalClients, cancellationToken);

        return TypedResults.Ok(staff
            .Select(s => ToResponse(s, contacts.GetValueOrDefault(s.UserId), limits.GetValueOrDefault(s.Id, StaffProfile.DefaultMaxSemiPersonalClients)))
            .OrderBy(s => s.Roles.Min()) // Owners first, then Managers, ...
            .ThenBy(s => s.FirstName, StringComparer.CurrentCultureIgnoreCase)
            .ToList());
    }

    private static List<string> RoleNames(GymUser member) => [.. member.Roles.Select(r => r.Role.ToString()).Order(StringComparer.Ordinal)];

    private static async Task<Results<Ok<StaffMemberResponse>, ProblemHttpResult>> SetRolesAsync(
        Guid gymUserId, SetStaffRolesRequest request, TenancyDbContext db, IIdentityApi identity, IAuditLog audit, CancellationToken cancellationToken)
    {
        if (await StaffQuery(db).FirstOrDefaultAsync(g => g.Id == gymUserId, cancellationToken) is not { } member)
        {
            return TenancyErrors.StaffNotFound.ToProblem();
        }

        if (member.HasRole(GymRole.Owner) && !request.Roles.Contains(GymRole.Owner)
            && await StaffRules.OtherActiveOwnersAsync(db, member.Id, cancellationToken) == 0)
        {
            return TenancyErrors.LastOwner.ToProblem();
        }

        var before = RoleNames(member);
        member.SetStaffRoles(request.Roles);
        audit.Record(db, new AuditRecord(
            AuditActions.StaffRolesChanged, "GymUser", member.Id,
            Before: new { roles = before }, After: new { roles = RoleNames(member) },
            SubjectGymUserId: member.Id, OwnerOnly: true));
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(ToResponse(member, await identity.GetContactAsync(member.UserId, cancellationToken)));
    }

    private static async Task<Results<Ok<StaffMemberResponse>, ProblemHttpResult>> SetLocationsAsync(
        Guid gymUserId, SetStaffLocationsRequest request, TenancyDbContext db, IIdentityApi identity, IAuditLog audit, CancellationToken cancellationToken)
    {
        if (await StaffQuery(db).FirstOrDefaultAsync(g => g.Id == gymUserId, cancellationToken) is not { } member)
        {
            return TenancyErrors.StaffNotFound.ToProblem();
        }

        if (!await StaffRules.AreActiveLocationsAsync(db, request.LocationIds, cancellationToken))
        {
            return ValidationProblems.Field("locationIds", TenancyErrors.LocationInvalid);
        }

        var names = await db.Locations.ToDictionaryAsync(l => l.Id, l => l.Name, cancellationToken);
        List<string> LocationNames() => [.. member.Locations.Select(l => names.GetValueOrDefault(l.LocationId, "")).Order(StringComparer.CurrentCulture)];
        var before = LocationNames();
        member.SetLocations(request.LocationIds);
        audit.Record(db, new AuditRecord(
            AuditActions.StaffLocationsChanged, "GymUser", member.Id,
            Before: new { locations = before }, After: new { locations = LocationNames() },
            SubjectGymUserId: member.Id, OwnerOnly: true));
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(ToResponse(member, await identity.GetContactAsync(member.UserId, cancellationToken)));
    }

    private static async Task<Results<Ok<StaffMemberResponse>, ProblemHttpResult>> SetProfileAsync(
        Guid gymUserId, SetStaffProfileRequest request, TenancyDbContext db, IIdentityApi identity, CancellationToken cancellationToken)
    {
        if (await StaffQuery(db).FirstOrDefaultAsync(g => g.Id == gymUserId, cancellationToken) is not { } member)
        {
            return TenancyErrors.StaffNotFound.ToProblem();
        }

        var profile = await db.StaffProfiles.FirstOrDefaultAsync(p => p.GymUserId == gymUserId, cancellationToken);
        if (profile is null)
        {
            profile = StaffProfile.For(member.GymId, member.Id);
            db.StaffProfiles.Add(profile);
        }

        // Lowering the limit below the current number of members takes no one away: it only stops new ones.
        profile.SetMaxSemiPersonalClients(request.MaxSemiPersonalClients);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(ToResponse(member, await identity.GetContactAsync(member.UserId, cancellationToken), profile.MaxSemiPersonalClients));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> RemoveAsync(
        Guid gymUserId, ITenantContext tenant, TenancyDbContext db, CancellationToken cancellationToken)
    {
        if (await StaffQuery(db).FirstOrDefaultAsync(g => g.Id == gymUserId, cancellationToken) is not { } member)
        {
            return TenancyErrors.StaffNotFound.ToProblem();
        }

        if (!StaffRules.MayRemove(tenant, member))
        {
            return TenancyErrors.StaffActionNotAllowed.ToProblem();
        }

        if (member.HasRole(GymRole.Owner) && await StaffRules.OtherActiveOwnersAsync(db, member.Id, cancellationToken) == 0)
        {
            return TenancyErrors.LastOwner.ToProblem();
        }

        member.RemoveFromStaff();
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }


    private static StaffMemberResponse ToResponse(GymUser s, UserContact? contact, int maxClients = StaffProfile.DefaultMaxSemiPersonalClients) => new(
        s.Id, s.UserId, contact?.FirstName ?? "", contact?.LastName ?? "", contact?.Email ?? "", s.Status.ToString(),
        [.. s.Roles.Select(r => r.Role).Order()], [.. s.Locations.Select(l => l.LocationId)], maxClients);
}
