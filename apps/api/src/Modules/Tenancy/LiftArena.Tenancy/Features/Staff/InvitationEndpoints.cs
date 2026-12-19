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

internal sealed record InviteStaffRequest(string Email, GymRole Role, IReadOnlyList<Guid> LocationIds);

/// <param name="Expired">Not accepted in 7 days: "Resend" gives a new link.</param>
internal sealed record InvitationResponse(
    Guid Id, string Email, GymRole Role, IReadOnlyList<Guid> LocationIds, DateTimeOffset ExpiresAt, bool Expired)
{
    public static InvitationResponse From(StaffInvitation i, DateTimeOffset now) =>
        new(i.Id, i.Email, i.Role, [.. i.Locations.Select(l => l.LocationId)], i.ExpiresAt, i.ExpiresAt <= now);
}

internal sealed class InviteStaffValidator : AbstractValidator<InviteStaffRequest>
{
    public InviteStaffValidator()
    {
        RuleFor(r => r.Email).NotEmpty().WithErrorCode("common.required")
            .EmailAddress().WithErrorCode("common.email_invalid").MaximumLength(320).WithErrorCode("common.too_long");
        RuleFor(r => r.Role).Must(StaffInvitation.StaffRoles.Contains).WithErrorCode(TenancyErrors.RoleInvalid);

        // Everyone but an Owner works somewhere specific; Owners act at every location.
        RuleFor(r => r.LocationIds).NotEmpty().WithErrorCode(TenancyErrors.LocationsRequired).When(r => r.Role != GymRole.Owner);
    }
}

/// <summary>
/// Staff invitations at one gym (#26, flow 2). Owners invite anyone; Managers invite FrontDesk / Trainer / Specialist to
/// their own locations (<see cref="StaffRules"/>). Saving queues the email (outbox); its link is created when it is sent.
/// </summary>
internal static class InvitationEndpoints
{
    public static void Map(RouteGroupBuilder gym)
    {
        var invitations = gym.MapGroup("/staff/invitations").WithTags("Staff");

        invitations.MapGet("/", ListAsync).WithName("GetStaffInvitations").WithSummary("Invitations not accepted yet")
            .RequirePermission(Permissions.StaffRead);

        invitations.MapPost("/", InviteAsync).WithName("InviteStaff").RefuseInDemo().WithSummary("Invite someone by email (replaces an open invitation to the same address)")
            .WithValidation<InviteStaffRequest>().RequirePermission(Permissions.StaffInvite)
            .ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status409Conflict);

        invitations.MapPost("/{id:guid}/resend", ResendAsync).WithName("ResendStaffInvitation").RefuseInDemo()
            .WithSummary("Send a new link (valid 7 days); the old link stops working").RequirePermission(Permissions.StaffInvite)
            .ProducesProblem(StatusCodes.Status404NotFound);

        invitations.MapDelete("/{id:guid}", CancelAsync).WithName("CancelStaffInvitation")
            .WithSummary("Cancel an invitation; its link stops working").RequirePermission(Permissions.StaffInvite)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static IQueryable<StaffInvitation> Pending(TenancyDbContext db) =>
        db.StaffInvitations.Include(i => i.Locations).Where(i => i.AcceptedAt == null && i.CancelledAt == null);

    private static async Task<Ok<List<InvitationResponse>>> ListAsync(TenancyDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var pending = await Pending(db).AsNoTracking().OrderBy(i => i.Email).ToListAsync(cancellationToken);
        return TypedResults.Ok(pending.Select(i => InvitationResponse.From(i, now)).ToList());
    }

    private static async Task<Results<Created<InvitationResponse>, ProblemHttpResult>> InviteAsync(
        InviteStaffRequest request, ITenantContext tenant, TenancyDbContext db, IIdentityApi identity, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var locationIds = request.Role == GymRole.Owner ? [] : request.LocationIds.Distinct().ToList();
        if (!StaffRules.MayInvite(tenant, request.Role, locationIds))
        {
            return TenancyErrors.StaffActionNotAllowed.ToProblem();
        }

        if (!await StaffRules.AreActiveLocationsAsync(db, locationIds, cancellationToken))
        {
            return ValidationProblems.Field("locationIds", TenancyErrors.LocationInvalid);
        }

        // Already here with this role? Then there's nothing to invite them to.
        if (await identity.FindUserIdByEmailAsync(request.Email, cancellationToken) is { } userId
            && await db.GymUsers.AnyAsync(
                g => g.UserId == userId && g.Status == GymUserStatus.Active && g.Roles.Any(r => r.Role == request.Role), cancellationToken))
        {
            return TenancyErrors.AlreadyStaff.ToProblem();
        }

        var now = clock.GetUtcNow();
        var email = StaffInvitation.NormalizeEmail(request.Email);
        foreach (var older in await Pending(db).Where(i => i.Email == email).ToListAsync(cancellationToken))
        {
            older.Cancel(now); // one open invitation per address: the new one replaces it
        }

        await db.SaveChangesAsync(cancellationToken); // the old one closes first (unique index on open invitations)

        var invitation = StaffInvitation.Create(tenant.GymId!.Value, email, request.Role, locationIds, tenant.GymUserId!.Value, now);
        db.StaffInvitations.Add(invitation);
        await db.SaveChangesAsync(cancellationToken); // invitation + StaffInvited (outbox) in one transaction

        return TypedResults.Created($"/api/v1/gyms/{tenant.GymId}/staff/invitations/{invitation.Id}", InvitationResponse.From(invitation, now));
    }

    private static async Task<Results<Ok<InvitationResponse>, ProblemHttpResult>> ResendAsync(
        Guid id, ITenantContext tenant, TenancyDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (await Pending(db).FirstOrDefaultAsync(i => i.Id == id, cancellationToken) is not { } invitation)
        {
            return TenancyErrors.InvitationNotFound.ToProblem();
        }

        if (!StaffRules.MayInvite(tenant, invitation.Role, [.. invitation.Locations.Select(l => l.LocationId)]))
        {
            return TenancyErrors.StaffActionNotAllowed.ToProblem();
        }

        var now = clock.GetUtcNow();
        invitation.Send(now);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(InvitationResponse.From(invitation, now));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> CancelAsync(
        Guid id, ITenantContext tenant, TenancyDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (await Pending(db).FirstOrDefaultAsync(i => i.Id == id, cancellationToken) is not { } invitation)
        {
            return TenancyErrors.InvitationNotFound.ToProblem();
        }

        if (!StaffRules.MayInvite(tenant, invitation.Role, [.. invitation.Locations.Select(l => l.LocationId)]))
        {
            return TenancyErrors.StaffActionNotAllowed.ToProblem();
        }

        invitation.Cancel(clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }
}
