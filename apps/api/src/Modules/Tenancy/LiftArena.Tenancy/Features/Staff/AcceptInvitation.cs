using FluentValidation;
using LiftArena.Identity.Contracts;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.SharedKernel.Web;
using LiftArena.Tenancy.Domain;
using LiftArena.Tenancy.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LiftArena.Tenancy.Features.Staff;

/// <summary>The token travels in the body, never in a URL of the API, so it doesn't end up in logs.</summary>
internal sealed record InvitationTokenRequest(string Token);

/// <param name="AccountExists">Whether the invited address has an account: the page offers "sign in" or "create account".</param>
internal sealed record InvitationPreviewResponse(
    string GymName, string GymSlug, GymRole Role, string Email, IReadOnlyList<string> LocationNames, bool AccountExists, DateTimeOffset ExpiresAt);

/// <summary>
/// Signed in: only the token. Not signed in: the token plus the new account's fields (the email is the invited one);
/// the account is created already confirmed, because opening the link proved the person owns the inbox.
/// </summary>
internal sealed record AcceptInvitationRequest(
    string Token,
    string? Password = null,
    string? FirstName = null,
    string? LastName = null,
    string? PhoneNumber = null,
    DateOnly? DateOfBirth = null,
    string? Gender = null,
    string? PreferredLanguage = null,
    string? EmergencyContactName = null,
    string? EmergencyContactPhone = null);

internal sealed record AcceptInvitationResponse(Guid GymId, string GymSlug, string GymName, string Email, IReadOnlyList<GymRole> Roles);

internal sealed class InvitationTokenValidator : AbstractValidator<InvitationTokenRequest>
{
    public InvitationTokenValidator() => RuleFor(r => r.Token).NotEmpty().WithErrorCode("common.required").MaximumLength(2000).WithErrorCode("common.too_long");
}

internal sealed class AcceptInvitationValidator : AbstractValidator<AcceptInvitationRequest>
{
    public AcceptInvitationValidator() => RuleFor(r => r.Token).NotEmpty().WithErrorCode("common.required").MaximumLength(2000).WithErrorCode("common.too_long");
}

/// <summary>
/// The invited person's side (#26): <c>/api/v1/invitations</c>, outside any gym route, because they aren't part of the
/// gym yet. The token says which gym; that gym is selected (row-level security) before anything is read.
/// </summary>
internal static class AcceptInvitationEndpoints
{
    public static void Map(RouteGroupBuilder invitations)
    {
        invitations.MapPost("/preview", PreviewAsync).WithName("PreviewInvitation")
            .WithSummary("What an invitation link is for (gym, role, whether the address has an account)")
            .WithValidation<InvitationTokenRequest>().RequireRateLimiting(RateLimitPolicies.Invitations)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        invitations.MapPost("/accept", AcceptAsync).WithName("AcceptInvitation")
            .WithSummary("Join the gym's staff: signed in (same email), or with the fields of a new account")
            .WithValidation<AcceptInvitationRequest>().RequireRateLimiting(RateLimitPolicies.Invitations)
            .ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<Results<Ok<InvitationPreviewResponse>, ProblemHttpResult>> PreviewAsync(
        InvitationTokenRequest request, InvitationTokens tokens, TenantContext tenant, TenancyDbContext db, IIdentityApi identity,
        TimeProvider clock, CancellationToken cancellationToken)
    {
        var found = await FindAsync(request.Token, tokens, tenant, db, clock, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error.ToProblem();
        }

        var (invitation, gym) = found.Value;
        var locationIds = invitation.Locations.Select(l => l.LocationId).ToList();
        var locationNames = await db.Locations.Where(l => locationIds.Contains(l.Id)).OrderBy(l => l.Name).Select(l => l.Name).ToListAsync(cancellationToken);
        var accountExists = await identity.FindUserIdByEmailAsync(invitation.Email, cancellationToken) is not null;
        return TypedResults.Ok(new InvitationPreviewResponse(gym.Name, gym.Slug, invitation.Role, invitation.Email, locationNames, accountExists, invitation.ExpiresAt));
    }

    private static async Task<Results<Ok<AcceptInvitationResponse>, ProblemHttpResult, ValidationProblem>> AcceptAsync(
        AcceptInvitationRequest request, ICurrentUser currentUser, InvitationTokens tokens, TenantContext tenant, TenancyDbContext db,
        IIdentityApi identity, TimeProvider clock, CancellationToken cancellationToken)
    {
        var found = await FindAsync(request.Token, tokens, tenant, db, clock, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error.ToProblem();
        }

        var (invitation, gym) = found.Value;
        Guid userId;
        if (currentUser.UserId is { } signedIn)
        {
            var contact = await identity.GetContactAsync(signedIn, cancellationToken);
            if (contact is null || StaffInvitation.NormalizeEmail(contact.Email) != invitation.Email)
            {
                return TenancyErrors.InvitationOtherEmail.ToProblem();
            }

            userId = signedIn;
        }
        else
        {
            var account = new NewAccount(
                invitation.Email, request.Password ?? "", request.FirstName ?? "", request.LastName ?? "", request.PhoneNumber ?? "",
                request.DateOfBirth ?? default, request.Gender ?? "", request.PreferredLanguage ?? "", request.EmergencyContactName,
                request.EmergencyContactPhone);
            var errors = identity.ValidateNewAccount(account);
            if (errors.Count > 0)
            {
                return ValidationProblems.Of(errors.ToDictionary());
            }

            // Identity saves the account in its own transaction. If joining below failed, the person can sign in and
            // accept again: the invitation stays open until the join is saved.
            if (await identity.CreateConfirmedAccountAsync(account, cancellationToken) is not { } created)
            {
                return TenancyErrors.InvitationAccountExists.ToProblem();
            }

            userId = created;
        }

        var now = clock.GetUtcNow();
        var gymUser = await db.GymUsers.Include(g => g.Roles).Include(g => g.Locations).FirstOrDefaultAsync(g => g.UserId == userId, cancellationToken);
        if (gymUser is null)
        {
            gymUser = GymUser.Join(gym.Id, userId, now);
            db.GymUsers.Add(gymUser);
        }
        else if (gymUser.Status == GymUserStatus.Suspended)
        {
            return TenancyErrors.MembershipSuspended.ToProblem();
        }

        gymUser.Rejoin();
        gymUser.AddRole(invitation.Role);
        foreach (var location in invitation.Locations)
        {
            gymUser.AssignLocation(location.LocationId);
        }

        invitation.Accept(userId, now);
        try
        {
            await db.SaveChangesAsync(cancellationToken); // membership, role, locations and "accepted": one transaction
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return TenancyErrors.InvitationUsed.ToProblem(); // the same link accepted twice at once
        }

        return TypedResults.Ok(new AcceptInvitationResponse(gym.Id, gym.Slug, gym.Name, invitation.Email, [.. gymUser.Roles.Select(r => r.Role).Order()]));
    }

    /// <summary>Reads the token, selects its gym and checks the invitation is the current, open one.</summary>
    private static async Task<Result<(StaffInvitation Invitation, Gym Gym)>> FindAsync(
        string token, InvitationTokens tokens, TenantContext tenant, TenancyDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (tokens.Read(token) is not { } payload)
        {
            return TenancyErrors.InvitationInvalid;
        }

        tenant.SelectGym(payload.GymId); // before any read: invitations are tenant data under RLS
        var invitation = await db.StaffInvitations.Include(i => i.Locations).FirstOrDefaultAsync(i => i.Id == payload.InvitationId, cancellationToken);
        if (invitation is null || invitation.CancelledAt is not null || invitation.TokenVersion != payload.TokenVersion)
        {
            return TenancyErrors.InvitationInvalid;
        }

        if (invitation.AcceptedAt is not null)
        {
            return TenancyErrors.InvitationUsed;
        }

        if (invitation.ExpiresAt <= clock.GetUtcNow())
        {
            return TenancyErrors.InvitationExpired;
        }

        var gym = await db.Gyms.SingleAsync(g => g.Id == payload.GymId, cancellationToken);
        return (invitation, gym);
    }
}
