using FluentValidation;
using LiftArena.Identity.Domain;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using LiftArena.Identity.Persistence;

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

        // Name and phone go together (same rule as the shared schema): a phone without a name is no use in an
        // emergency, and a name without a phone even less.
        RuleFor(r => r.EmergencyContactName).NotEmpty().WithErrorCode("common.required")
            .When(r => !string.IsNullOrWhiteSpace(r.EmergencyContactPhone));
        RuleFor(r => r.EmergencyContactPhone).NotEmpty().WithErrorCode("common.required")
            .When(r => !string.IsNullOrWhiteSpace(r.EmergencyContactName));

        RuleFor(r => r.DateOfBirth)
            .Must(d => d < DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime) && d.Year >= 1900)
            .WithErrorCode(IdentityErrors.DateOfBirthInvalid);
        RuleFor(r => r.Gender).IsEnumName(typeof(Gender), caseSensitive: true).WithErrorCode(IdentityErrors.GenderInvalid);
        RuleFor(r => r.PreferredLanguage).Must(l => l is "mk" or "en").WithErrorCode(IdentityErrors.LanguageInvalid);
    }
}

/// <summary>
/// Registration answers the same whether or not the email already has an account (202 "check your inbox"), so it
/// can't be used to find out who is registered. The owner of an existing address gets an email instead: the
/// confirmation again if the account was never confirmed, otherwise "you already have an account".
/// </summary>
internal sealed class RegisterHandler(
    UserManager<User> users, IPasswordHasher<User> hasher, IdentityModuleDbContext db, TimeProvider clock)
{
    public async Task<Result> HandleAsync(RegisterRequest request, CancellationToken cancellationToken)
    {
        var email = request.Email.Trim();
        var existing = await users.FindByEmailAsync(email);
        if (existing is not null)
        {
            // A new account costs a password hash (PBKDF2, deliberately slow); do the same work here so the answer
            // takes as long either way and timing doesn't give the existing account away.
            hasher.HashPassword(existing, request.Password);
            await NotifyExistingAccountAsync(existing, cancellationToken);
            return Result.Success();
        }

        var user = User.Register(
            email, request.FirstName.Trim(), request.LastName.Trim(), request.PhoneNumber,
            request.DateOfBirth, Enum.Parse<Gender>(request.Gender), request.PreferredLanguage,
            request.EmergencyContactName?.Trim(), request.EmergencyContactPhone, clock.GetUtcNow());

        // Hashes the password (PBKDF2) and saves the user; the confirmation email is queued in the same transaction.
        var result = await users.CreateAsync(user, request.Password);
        if (result.Succeeded || result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.DuplicateEmail)))
        {
            // Duplicate here = a parallel request registered the same address a moment ago; it sends the email.
            return Result.Success();
        }

        return Error.Validation(IdentityErrors.PasswordTooShort, string.Join(" ", result.Errors.Select(e => e.Description)));
    }

    private async Task NotifyExistingAccountAsync(User user, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (user.EmailConfirmed)
        {
            user.ReportRegistrationAttempt(now);
        }
        else
        {
            user.RequestConfirmationEmail(now);
        }

        await db.SaveChangesAsync(cancellationToken); // the event goes to the outbox; the email is sent from there
    }
}

internal static class RegisterEndpoint
{
    public static void Map(RouteGroupBuilder auth) =>
        auth.MapPost("/register", HandleAsync)
            .WithName("Register")
            .WithSummary("Create an account; always answers 202 and an email explains the next step")
            .WithValidation<RegisterRequest>()
            .RequireRateLimiting(RateLimitPolicies.Register);

    private static async Task<Results<Accepted, ProblemHttpResult>> HandleAsync(
        RegisterRequest request, RegisterHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(request, cancellationToken);
        return result.IsFailure ? result.Error.ToProblem() : TypedResults.Accepted((string?)null);
    }
}
