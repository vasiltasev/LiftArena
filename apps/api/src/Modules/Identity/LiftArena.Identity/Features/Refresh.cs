using LiftArena.SharedKernel.Authorization;
using FluentValidation;
using LiftArena.Identity.Domain;
using LiftArena.Identity.Tokens;
using LiftArena.SharedKernel.Web;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using LiftArena.SharedKernel.Persistence;

namespace LiftArena.Identity.Features;

/// <summary>
/// The refresh token travels in the body: the web keeps it in browser storage and mobile in SecureStore (ADR 0007).
/// With an own domain the web switches to an httpOnly cookie; this endpoint will then also read it from there.
/// </summary>
internal sealed record RefreshRequest(string RefreshToken);

internal sealed class RefreshValidator : AbstractValidator<RefreshRequest>
{
    public RefreshValidator() => RuleFor(r => r.RefreshToken).NotEmpty().WithErrorCode("common.required").MaximumLength(200).WithErrorCode("common.too_long");
}

internal static class SessionEndpoints
{
    public static void Map(RouteGroupBuilder auth)
    {
        auth.MapPost("/refresh", RefreshAsync)
            .WithName("RefreshToken")
            .WithSummary("Exchange a refresh token for new tokens (the old one stops working)")
            .WithValidation<RefreshRequest>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        auth.MapPost("/logout", LogoutAsync)
            .WithName("Logout")
            .WithSummary("End this device's session")
            .WithValidation<RefreshRequest>();

        auth.MapPost("/logout-all", LogoutAllAsync)
            .WithName("LogoutAll").RefuseInDemo()
            .WithSummary("End every session of the signed-in user (all devices)")
            .RequireAuthorization();
    }

    private static async Task<Results<Ok<TokenResponse>, ProblemHttpResult>> RefreshAsync(
        RefreshRequest request, RefreshTokens tokens, CancellationToken cancellationToken)
    {
        var result = await tokens.RotateAsync(request.RefreshToken, cancellationToken);
        return result.IsFailure ? result.Error.ToProblem() : TypedResults.Ok(TokenResponse.From(result.Value));
    }

    private static async Task<NoContent> LogoutAsync(RefreshRequest request, RefreshTokens tokens, CancellationToken cancellationToken)
    {
        await tokens.EndSessionByTokenAsync(request.RefreshToken, cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> LogoutAllAsync(ICurrentUser currentUser, RefreshTokens tokens, CancellationToken cancellationToken)
    {
        await tokens.EndAllSessionsAsync(currentUser.UserId!.Value, SessionEndReason.LogoutAll, cancellationToken);
        return TypedResults.NoContent();
    }
}
