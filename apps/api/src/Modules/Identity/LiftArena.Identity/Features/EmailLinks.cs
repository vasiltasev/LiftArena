using FluentValidation;
using LiftArena.Identity.Domain;
using LiftArena.Identity.Tokens;
using LiftArena.SharedKernel.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.WebUtilities;
using System.Text;
using LiftArena.Identity.Persistence;

namespace LiftArena.Identity.Features;

internal sealed record AccountEmailRequest(string Email);

/// <summary>From the link in the email: /confirm-email?userId=...&amp;token=... on the web app.</summary>
internal sealed record ConfirmEmailRequest(Guid UserId, string Token);

internal sealed record ResetPasswordRequest(Guid UserId, string Token, string NewPassword);

internal sealed class EmailRequestValidator : AbstractValidator<AccountEmailRequest>
{
    public EmailRequestValidator() => RuleFor(r => r.Email).EmailAddress().WithErrorCode("common.email_invalid");
}

internal sealed class ConfirmEmailValidator : AbstractValidator<ConfirmEmailRequest>
{
    public ConfirmEmailValidator() => RuleFor(r => r.Token).NotEmpty().WithErrorCode("common.required");
}

internal sealed class ResetPasswordValidator : AbstractValidator<ResetPasswordRequest>
{
    public ResetPasswordValidator()
    {
        RuleFor(r => r.Token).NotEmpty().WithErrorCode("common.required");
        RuleFor(r => r.NewPassword).MinimumLength(10).WithErrorCode(IdentityErrors.PasswordTooShort)
            .MaximumLength(128).WithErrorCode("common.too_long");
    }
}

/// <summary>
/// Confirmation and password reset. The links' tokens are Identity's signed Data Protection tokens, base64url-encoded
/// for the URL. "Resend" and "forgot" always answer 202, whether or not the address has an account, so nobody can use
/// them to find out who is registered.
/// </summary>
internal static class EmailLinkEndpoints
{
    public static void Map(RouteGroupBuilder auth)
    {
        auth.MapPost("/confirm-email", ConfirmAsync)
            .WithName("ConfirmEmail")
            .WithSummary("Confirm the email address with the token from the email")
            .WithValidation<ConfirmEmailRequest>();

        auth.MapPost("/resend-confirmation", ResendAsync)
            .WithName("ResendConfirmation")
            .WithSummary("Send the confirmation email again")
            .WithValidation<AccountEmailRequest>()
            .RequireRateLimiting(RateLimitPolicies.AccountEmail);

        auth.MapPost("/forgot-password", ForgotAsync)
            .WithName("ForgotPassword")
            .WithSummary("Email a password reset link")
            .WithValidation<AccountEmailRequest>()
            .RequireRateLimiting(RateLimitPolicies.AccountEmail);

        auth.MapPost("/reset-password", ResetAsync)
            .WithName("ResetPassword")
            .WithSummary("Set a new password with the token from the email; logs out every device")
            .WithValidation<ResetPasswordRequest>();
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> ConfirmAsync(
        ConfirmEmailRequest request, UserManager<User> users)
    {
        var user = await users.FindByIdAsync(request.UserId.ToString());
        if (user is null || Decode(request.Token) is not { } token)
        {
            return IdentityErrors.LinkInvalid.ToProblem();
        }

        if (user.EmailConfirmed)
        {
            return TypedResults.NoContent(); // clicking the link twice is fine
        }

        var result = await users.ConfirmEmailAsync(user, token);
        return result.Succeeded ? TypedResults.NoContent() : IdentityErrors.LinkInvalid.ToProblem();
    }

    private static async Task<Accepted> ResendAsync(
        AccountEmailRequest request, UserManager<User> users, IdentityModuleDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        var user = await users.FindByEmailAsync(request.Email.Trim());
        if (user is { EmailConfirmed: false })
        {
            user.RequestConfirmationEmail(clock.GetUtcNow());
            await db.SaveChangesAsync(cancellationToken); // writes the event to the outbox
        }

        return TypedResults.Accepted((string?)null);
    }

    private static async Task<Accepted> ForgotAsync(
        AccountEmailRequest request, UserManager<User> users, IdentityModuleDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        var user = await users.FindByEmailAsync(request.Email.Trim());
        if (user is not null && user.DeletedAt is null)
        {
            user.RequestPasswordReset(clock.GetUtcNow());
            await db.SaveChangesAsync(cancellationToken);
        }

        return TypedResults.Accepted((string?)null);
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> ResetAsync(
        ResetPasswordRequest request, UserManager<User> users, RefreshTokens tokens, CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(request.UserId.ToString());
        if (user is null || Decode(request.Token) is not { } token)
        {
            return IdentityErrors.LinkInvalid.ToProblem();
        }

        var result = await users.ResetPasswordAsync(user, token, request.NewPassword);
        if (!result.Succeeded)
        {
            return IdentityErrors.LinkInvalid.ToProblem();
        }

        // Whoever knew the old password (or stole a session) is logged out everywhere.
        await tokens.EndAllSessionsAsync(user.Id, SessionEndReason.PasswordReset, cancellationToken);
        return TypedResults.NoContent();
    }

    internal static string Encode(string token) => WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));

    private static string? Decode(string token)
    {
        try
        {
            return Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(token));
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
