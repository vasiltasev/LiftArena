using FluentValidation;
using LiftArena.Identity.Domain;
using LiftArena.Identity.Tokens;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;

namespace LiftArena.Identity.Features;

/// <param name="DeviceName">Shown in "my sessions", e.g. "iPhone 15". Falls back to the User-Agent.</param>
internal sealed record LoginRequest(string Email, string Password, string? DeviceName);

internal sealed record TokenResponse(string AccessToken, DateTimeOffset AccessTokenExpiresAt, string RefreshToken, DateTimeOffset RefreshTokenExpiresAt)
{
    public static TokenResponse From(TokenPair pair) =>
        new(pair.AccessToken, pair.AccessTokenExpiresAt, pair.RefreshToken, pair.RefreshTokenExpiresAt);
}

internal sealed class LoginValidator : AbstractValidator<LoginRequest>
{
    public LoginValidator()
    {
        RuleFor(r => r.Email).NotEmpty().WithErrorCode("common.required");
        RuleFor(r => r.Password).NotEmpty().WithErrorCode("common.required");
        RuleFor(r => r.DeviceName).MaximumLength(100).WithErrorCode("common.too_long");
    }
}

internal sealed class LoginHandler(UserManager<User> users, IPasswordHasher<User> hasher, RefreshTokens tokens, LoginThrottle throttle)
{
    // Checked when the email is unknown, so "no such account" takes as long as "wrong password" (no timing hint).
    private static readonly Lazy<string> DummyHash = new(() => new PasswordHasher<User>().HashPassword(null!, "not-a-real-password"));

    public async Task<Result<TokenPair>> HandleAsync(LoginRequest request, string deviceName, string? clientIp, CancellationToken cancellationToken)
    {
        var email = request.Email.Trim();
        var user = await users.FindByEmailAsync(email);
        if (user is null)
        {
            hasher.VerifyHashedPassword(null!, DummyHash.Value, request.Password);
            throttle.RecordFailure(email, clientIp); // counted like a real account, so the answers look the same
            return IdentityErrors.InvalidCredentials;
        }

        if (!await users.CheckPasswordAsync(user, request.Password))
        {
            throttle.RecordFailure(email, clientIp);
            return IdentityErrors.InvalidCredentials;
        }

        throttle.RecordSuccess(email, clientIp);

        // Only after the password is right, so this doesn't reveal which emails have accounts.
        if (!user.EmailConfirmed)
        {
            return IdentityErrors.EmailNotConfirmed;
        }

        return await tokens.StartSessionAsync(user, deviceName, cancellationToken);
    }
}

internal static class LoginEndpoint
{
    public static void Map(RouteGroupBuilder auth) =>
        auth.MapPost("/login", HandleAsync)
            .WithName("Login")
            .WithSummary("Log in; returns an access token and a refresh token")
            .WithValidation<LoginRequest>()
            .RequireRateLimiting(RateLimitPolicies.Login)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

    private static async Task<Results<Ok<TokenResponse>, ProblemHttpResult>> HandleAsync(
        LoginRequest request, LoginHandler handler, LoginThrottle throttle, HttpContext http, CancellationToken cancellationToken)
    {
        var clientIp = http.Connection.RemoteIpAddress?.ToString();
        if (throttle.RetryAfter(request.Email, clientIp) is { } wait)
        {
            http.Response.Headers.RetryAfter = ((int)Math.Ceiling(wait.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
            return IdentityErrors.TooManyAttempts.ToProblem();
        }

        var result = await handler.HandleAsync(request, DeviceName(request.DeviceName, http), clientIp, cancellationToken);
        return result.IsFailure ? result.Error.ToProblem() : TypedResults.Ok(TokenResponse.From(result.Value));
    }

    internal static string DeviceName(string? given, HttpContext http)
    {
        var name = !string.IsNullOrWhiteSpace(given) ? given : http.Request.Headers.UserAgent.ToString();
        name = string.IsNullOrWhiteSpace(name) ? "Unknown device" : name.Trim();
        return name.Length <= 100 ? name : name[..100];
    }
}
