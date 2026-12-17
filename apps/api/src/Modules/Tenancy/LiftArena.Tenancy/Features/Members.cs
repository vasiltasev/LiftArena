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

namespace LiftArena.Tenancy.Features;

internal sealed record MemberListItem(
    Guid GymUserId, Guid UserId, string FirstName, string LastName, string Email, string PhoneNumber, string Status, DateTimeOffset JoinedAt);

internal sealed record MemberPage(IReadOnlyList<MemberListItem> Items, int Page, int PageSize, int TotalCount);

/// <param name="Notes">Staff-only notes about the person at this gym.</param>
internal sealed record MemberDetailResponse(
    Guid GymUserId, Guid UserId, string Status, DateTimeOffset JoinedAt, string? Notes, IReadOnlyList<GymRole> Roles, PersonProfile? Profile);

/// <summary>PATCH: only the fields sent change. Status: Active or Suspended (suspended people can't use the gym).</summary>
internal sealed record UpdateMemberRequest(string? Notes, string? Status);

internal sealed class UpdateMemberValidator : AbstractValidator<UpdateMemberRequest>
{
    public UpdateMemberValidator()
    {
        RuleFor(r => r.Notes).MaximumLength(2000).WithErrorCode("common.too_long");
        RuleFor(r => r.Status).Must(s => s is "Active" or "Suspended").WithErrorCode(TenancyErrors.MemberStatusInvalid).When(r => r.Status is not null);
    }
}

/// <summary>
/// The member list and member detail (#29), for the desk: Owner, Manager, FrontDesk read; Owner and Manager edit notes
/// and suspend / reinstate. Who belongs to the gym is Tenancy's; names and contacts are Identity's, so Tenancy hands
/// Identity the gym's member IDs and Identity searches, sorts and pages them (no table joins across modules). That is
/// fine up to a few thousand members per gym; beyond that, a search read model would replace it.
/// </summary>
internal static class MemberEndpoints
{
    public const int DefaultPageSize = 25;

    public static void Map(RouteGroupBuilder gym)
    {
        var members = gym.MapGroup("/members").WithTags("Members");

        members.MapGet("/", ListAsync).WithName("GetMembers").WithSummary("Members: search by name, email or phone; filter by status; pages")
            .RequirePermission(Permissions.MembersRead);

        members.MapGet("/{gymUserId:guid}", GetAsync).WithName("GetMember").WithSummary("One member: profile, status, notes")
            .RequirePermission(Permissions.MembersRead).ProducesProblem(StatusCodes.Status404NotFound);

        members.MapPatch("/{gymUserId:guid}", UpdateAsync).WithName("UpdateMember").WithSummary("Notes, suspend or reinstate (send only what changes)")
            .WithValidation<UpdateMemberRequest>().RequirePermission(Permissions.MembersEdit)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static IQueryable<GymUser> MembersQuery(TenancyDbContext db) =>
        db.GymUsers.Where(g => g.Status != GymUserStatus.Left && g.Roles.Any(r => r.Role == GymRole.Member));

    /// <param name="status">Active or Suspended; empty = both.</param>
    private static async Task<Ok<MemberPage>> ListAsync(
        TenancyDbContext db, IIdentityApi identity, CancellationToken cancellationToken,
        string? search = null, string? status = null, int page = 1, int pageSize = DefaultPageSize)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var query = MembersQuery(db).AsNoTracking();
        if (Enum.TryParse<GymUserStatus>(status, out var wanted) && wanted != GymUserStatus.Left)
        {
            query = query.Where(g => g.Status == wanted);
        }

        var presences = await query.Select(g => new { g.Id, g.UserId, g.Status, g.JoinedAt }).ToListAsync(cancellationToken);
        var people = await identity.SearchPeopleAsync([.. presences.Select(p => p.UserId)], search, page, pageSize, cancellationToken);
        var byUser = presences.ToDictionary(p => p.UserId);

        var items = people.Items.Select(person =>
        {
            var presence = byUser[person.UserId];
            return new MemberListItem(presence.Id, person.UserId, person.FirstName, person.LastName, person.Email, person.PhoneNumber, presence.Status.ToString(), presence.JoinedAt);
        }).ToList();
        return TypedResults.Ok(new MemberPage(items, page, pageSize, people.TotalCount));
    }

    private static async Task<Results<Ok<MemberDetailResponse>, ProblemHttpResult>> GetAsync(
        Guid gymUserId, TenancyDbContext db, IIdentityApi identity, CancellationToken cancellationToken)
    {
        if (await MembersQuery(db).AsNoTracking().Include(g => g.Roles).FirstOrDefaultAsync(g => g.Id == gymUserId, cancellationToken) is not { } member)
        {
            return TenancyErrors.MemberNotFound.ToProblem();
        }

        return TypedResults.Ok(await ToDetailAsync(member, identity, cancellationToken));
    }

    private static async Task<Results<Ok<MemberDetailResponse>, ProblemHttpResult>> UpdateAsync(
        Guid gymUserId, UpdateMemberRequest request, TenancyDbContext db, IIdentityApi identity, IAuditLog audit, CancellationToken cancellationToken)
    {
        if (await MembersQuery(db).Include(g => g.Roles).FirstOrDefaultAsync(g => g.Id == gymUserId, cancellationToken) is not { } member)
        {
            return TenancyErrors.MemberNotFound.ToProblem();
        }

        if (request.Status is not null)
        {
            // Suspending blocks the whole presence; for staff that's the Staff page's job (remove from staff), not this one.
            if (member.Roles.Any(r => r.Role != GymRole.Member))
            {
                return TenancyErrors.MemberIsStaff.ToProblem();
            }

            var before = member.Status;
            if (request.Status == "Suspended")
            {
                member.Suspend();
            }
            else
            {
                member.Reinstate();
            }

            if (member.Status != before)
            {
                audit.Record(db, new AuditRecord(
                    member.Status == GymUserStatus.Suspended ? AuditActions.MemberSuspended : AuditActions.MemberReinstated, "GymUser", member.Id,
                    Before: new { status = before }, After: new { status = member.Status }, SubjectGymUserId: member.Id));
            }
        }

        if (request.Notes is not null)
        {
            member.ChangeNotes(request.Notes);
        }

        await db.SaveChangesAsync(cancellationToken); // also drops the access cache: a suspension applies at once
        return TypedResults.Ok(await ToDetailAsync(member, identity, cancellationToken));
    }

    private static async Task<MemberDetailResponse> ToDetailAsync(GymUser member, IIdentityApi identity, CancellationToken cancellationToken) => new(
        member.Id, member.UserId, member.Status.ToString(), member.JoinedAt, member.Notes, [.. member.Roles.Select(r => r.Role).Order()],
        await identity.GetProfileAsync(member.UserId, cancellationToken));
}
