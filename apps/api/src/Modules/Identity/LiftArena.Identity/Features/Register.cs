using FluentValidation;
using LiftArena.Identity.Domain;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;

namespace LiftArena.Identity.Features;

/// <summary>Everything the mobile app's 3 registration steps collect, sent in one request.</summary>
internal sealed record RegisterRequest(
    string Email,
    string Password,
    string FirstName,
    string LastName,
    string PhoneNumber,
    DateOnly DateOfBirth,
    string Gender,
    string PreferredLanguage,
    string? EmergencyContactName,
    string? EmergencyContactPhone);

internal sealed record RegisterResponse(Guid UserId);

internal sealed class RegisterValidator : AbstractValidator<RegisterRequest>
{
    public RegisterValidator(TimeProvider clock)
    {
        RuleFor(r => r.Email).NotEmpty().WithErrorCode("common.required")
            .EmailAddress().WithErrorCode("common.email_invalid").MaximumLength(320).WithErrorCode("common.too_long");

        // Length over complexity rules (current NIST guidance): 10+ characters, any characters.
        RuleFor(r => r.Password).MinimumLength(10).WithErrorCode(IdentityErrors.PasswordTooShort)
            .MaximumLength(128).WithErrorCode("common.too_long");

        RuleFor(r => r.FirstName).NotEmpty().WithErrorCode("common.required").MaximumLength(100).WithErrorCode("common.too_long");
        RuleFor(r => r.LastName).NotEmpty().WithErrorCode("common.required").MaximumLength(100).WithErrorCode("common.too_long");
        RuleFor(r => r.PhoneNumber).Matches(@"^\+[1-9]\d{7,14}$").WithErrorCode("common.phone_invalid");
        RuleFor(r => r.EmergencyContactPhone).Matches(@"^\+[1-9]\d{7,14}$").WithErrorCode("common.phone_invalid")
            .When(r => !string.IsNullOrEmpty(r.EmergencyContactPhone));
        RuleFor(r => r.EmergencyContactName).MaximumLength(200).WithErrorCode("common.too_long");

        RuleFor(r => r.DateOfBirth)
            .Must(d => d < DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime) && d.Year >= 1900)
            .WithErrorCode(IdentityErrors.DateOfBirthInvalid);
        RuleFor(r => r.Gender).IsEnumName(typeof(Gender), caseSensitive: true).WithErrorCode(IdentityErrors.GenderInvalid);
        RuleFor(r => r.PreferredLanguage).Must(l => l is "mk" or "en").WithErrorCode(IdentityErrors.LanguageInvalid);
    }
}

internal sealed class RegisterHandler(UserManager<User> users, TimeProvider clock)
{
    public async Task<Result<RegisterResponse>> HandleAsync(RegisterRequest request, CancellationToken cancellationToken)
    {
        if (await users.FindByEmailAsync(request.Email) is not null)
        {
            return IdentityErrors.EmailTaken;
        }

        var user = User.Register(
            request.Email.Trim(), request.FirstName.Trim(), request.LastName.Trim(), request.PhoneNumber,
            request.DateOfBirth, Enum.Parse<Gender>(request.Gender), request.PreferredLanguage,
            request.EmergencyContactName?.Trim(), request.EmergencyContactPhone, clock.GetUtcNow());

        // Hashes the password (PBKDF2) and saves the user; the confirmation email is queued in the same transaction.
        var result = await users.CreateAsync(user, request.Password);
        if (!result.Succeeded)
        {
            return result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.DuplicateEmail))
                ? IdentityErrors.EmailTaken
                : Error.Validation(IdentityErrors.PasswordTooShort, string.Join(" ", result.Errors.Select(e => e.Description)));
        }

        return new RegisterResponse(user.Id);
    }
}

internal static class RegisterEndpoint
{
    public static void Map(RouteGroupBuilder auth) =>
        auth.MapPost("/register", HandleAsync)
            .WithName("Register")
            .WithSummary("Create an account; a confirmation email is sent")
            .WithValidation<RegisterRequest>()
            .RequireRateLimiting(RateLimitPolicies.Register)
            .ProducesProblem(StatusCodes.Status409Conflict);

    private static async Task<Results<Created<RegisterResponse>, ProblemHttpResult>> HandleAsync(
        RegisterRequest request, RegisterHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(request, cancellationToken);
        return result.IsFailure ? result.Error.ToProblem() : TypedResults.Created("/api/v1/me", result.Value);
    }
}
