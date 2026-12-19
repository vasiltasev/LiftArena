using LiftArena.SharedKernel.Authorization;
using FluentValidation;
using LiftArena.Identity.Domain;
using LiftArena.Identity.Persistence;
using LiftArena.Identity.Tokens;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Storage;
using LiftArena.SharedKernel.Web;
using LiftArena.Tenancy.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Identity.Features;

internal sealed record MeResponse(
    Guid Id,
    string Email,
    bool EmailConfirmed,
    string FirstName,
    string LastName,
    string PhoneNumber,
    DateOnly DateOfBirth,
    string Gender,
    string? EmergencyContactName,
    string? EmergencyContactPhone,
    string PreferredLanguage,
    Uri? PhotoUrl,
    bool IsPlatformAdmin,
    bool IsDemo);

/// <summary>PATCH: every field optional; only the ones sent change. Empty emergency contact fields clear them.</summary>
internal sealed record UpdateMeRequest(
    string? FirstName,
    string? LastName,
    string? PhoneNumber,
    DateOnly? DateOfBirth,
    string? Gender,
    string? PreferredLanguage,
    string? EmergencyContactName,
    string? EmergencyContactPhone);

internal sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

internal sealed record DeleteMeRequest(string Password);

internal sealed class UpdateMeValidator : AbstractValidator<UpdateMeRequest>
{
    public UpdateMeValidator(TimeProvider clock)
    {
        RuleFor(r => r.FirstName).NotEmpty().WithErrorCode("common.required").MaximumLength(100).WithErrorCode("common.too_long").When(r => r.FirstName is not null);
        RuleFor(r => r.LastName).NotEmpty().WithErrorCode("common.required").MaximumLength(100).WithErrorCode("common.too_long").When(r => r.LastName is not null);
        RuleFor(r => r.PhoneNumber).Matches(@"^\+[1-9]\d{7,14}$").WithErrorCode("common.phone_invalid").When(r => r.PhoneNumber is not null);
        RuleFor(r => r.EmergencyContactPhone).Matches(@"^\+[1-9]\d{7,14}$").WithErrorCode("common.phone_invalid")
            .When(r => !string.IsNullOrEmpty(r.EmergencyContactPhone));
        RuleFor(r => r.EmergencyContactName).MaximumLength(200).WithErrorCode("common.too_long");
        RuleFor(r => r.DateOfBirth)
            .Must(d => d < DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime) && d!.Value.Year >= 1900)
            .WithErrorCode(IdentityErrors.DateOfBirthInvalid).When(r => r.DateOfBirth is not null);
        RuleFor(r => r.Gender).IsEnumName(typeof(Gender), caseSensitive: true).WithErrorCode(IdentityErrors.GenderInvalid).When(r => r.Gender is not null);
        RuleFor(r => r.PreferredLanguage).Must(l => l is "mk" or "en").WithErrorCode(IdentityErrors.LanguageInvalid).When(r => r.PreferredLanguage is not null);
    }
}

internal sealed class ChangePasswordValidator : AbstractValidator<ChangePasswordRequest>
{
    public ChangePasswordValidator()
    {
        RuleFor(r => r.CurrentPassword).NotEmpty().WithErrorCode("common.required");
        RuleFor(r => r.NewPassword).MinimumLength(10).WithErrorCode(IdentityErrors.PasswordTooShort)
            .MaximumLength(128).WithErrorCode("common.too_long");
    }
}

internal sealed class DeleteMeValidator : AbstractValidator<DeleteMeRequest>
{
    public DeleteMeValidator() => RuleFor(r => r.Password).NotEmpty().WithErrorCode("common.required");
}

/// <summary>The signed-in person's own account: profile, password, deletion.</summary>
internal static class MeEndpoints
{
    public static void Map(RouteGroupBuilder me)
    {
        me.MapGet("/", GetAsync).WithName("GetMe").WithSummary("My profile").RequireAuthorization();

        me.MapPatch("/", UpdateAsync)
            .WithName("UpdateMe").RefuseInDemo()
            .WithSummary("Edit my personal details and language (send only the fields that change)")
            .WithValidation<UpdateMeRequest>()
            .RequireAuthorization();

        me.MapPost("/change-password", ChangePasswordAsync)
            .WithName("ChangePassword").RefuseInDemo()
            .WithSummary("Change my password; logs out my other devices")
            .WithValidation<ChangePasswordRequest>()
            .RequireAuthorization();

        me.MapDelete("/", DeleteAsync)
            .WithName("DeleteMe").RefuseInDemo()
            .WithSummary("Delete my account (personal data is anonymized, history stays)")
            .WithValidation<DeleteMeRequest>()
            .RequireAuthorization()
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    internal static async Task<MeResponse> ToResponseAsync(User user, IFileStorage files, CancellationToken cancellationToken)
    {
        Uri? photo = null;
        if (user.ProfilePhotoBlob is { } blob)
        {
            photo = (await files.CreateReadLinkAsync(PhotoEndpoints.Container, blob, TimeSpan.FromHours(1), cancellationToken)).Url;
        }

        return new MeResponse(
            user.Id, user.Email, user.EmailConfirmed, user.FirstName, user.LastName, user.PhoneNumber, user.DateOfBirth,
            user.Gender.ToString(), user.EmergencyContactName, user.EmergencyContactPhone, user.PreferredLanguage, photo,
            user.IsPlatformAdmin,
            DemoAccounts.IsDemoEmail(user.Email));
    }

    internal static Task<User> CurrentAsync(IdentityModuleDbContext db, ICurrentUser currentUser, CancellationToken cancellationToken) =>
        db.Users.SingleAsync(u => u.Id == currentUser.UserId, cancellationToken);

    private static async Task<Ok<MeResponse>> GetAsync(
        ICurrentUser currentUser, IdentityModuleDbContext db, IFileStorage files, CancellationToken cancellationToken) =>
        TypedResults.Ok(await ToResponseAsync(await CurrentAsync(db, currentUser, cancellationToken), files, cancellationToken));

    private static async Task<Results<Ok<MeResponse>, ValidationProblem>> UpdateAsync(
        UpdateMeRequest request, ICurrentUser currentUser, IdentityModuleDbContext db, IFileStorage files, CancellationToken cancellationToken)
    {
        var user = await CurrentAsync(db, currentUser, cancellationToken);
        user.UpdateProfile(
            request.FirstName, request.LastName, request.PhoneNumber, request.DateOfBirth,
            request.Gender is null ? null : Enum.Parse<Gender>(request.Gender), request.PreferredLanguage,
            request.EmergencyContactName, request.EmergencyContactPhone);

        // Emergency contact name and phone go together. Checked on the result, not the request: a PATCH may send only
        // one of them, which is fine when the other is already stored.
        if ((user.EmergencyContactName is null) != (user.EmergencyContactPhone is null))
        {
            var missing = user.EmergencyContactName is null ? "emergencyContactName" : "emergencyContactPhone";
            return TypedResults.ValidationProblem(
                new Dictionary<string, string[]> { [missing] = ["common.required"] },
                title: "One or more fields are invalid.",
                extensions: new Dictionary<string, object?> { ["code"] = "common.validation_failed" });
        }

        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await ToResponseAsync(user, files, cancellationToken));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> ChangePasswordAsync(
        ChangePasswordRequest request, ICurrentUser currentUser, HttpContext http, UserManager<User> users,
        IdentityModuleDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        var user = await CurrentAsync(db, currentUser, cancellationToken);
        var result = await users.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!result.Succeeded)
        {
            return IdentityErrors.WrongPassword.ToProblem();
        }

        // Other devices are logged out; this one keeps working.
        var current = Guid.TryParse(http.User.FindFirst(AccessTokens.SessionClaim)?.Value, out var sid) ? sid : Guid.Empty;
        var now = clock.GetUtcNow();
        foreach (var session in await db.Sessions.Where(s => s.UserId == user.Id && s.EndedAt == null && s.Id != current).ToListAsync(cancellationToken))
        {
            session.End(SessionEndReason.LogoutAll, now);
        }

        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteAsync(
        [FromBody] DeleteMeRequest request, ICurrentUser currentUser, UserManager<User> users, IdentityModuleDbContext db,
        ITenancyApi tenancy, IFileStorage files, TimeProvider clock, CancellationToken cancellationToken)
    {
        var user = await CurrentAsync(db, currentUser, cancellationToken);

        // Asked again for the password, so a stolen session (or an unlocked phone) can't delete the account.
        if (!await users.CheckPasswordAsync(user, request.Password))
        {
            return IdentityErrors.WrongPassword.ToProblem();
        }

        if ((await tenancy.GetGymsWhereSoleOwnerAsync(user.Id, cancellationToken)).Count > 0)
        {
            return IdentityErrors.SoleOwner.ToProblem();
        }

        var photo = user.ProfilePhotoBlob;
        var now = clock.GetUtcNow();
        user.Anonymize(now);
        foreach (var session in await db.Sessions.Where(s => s.UserId == user.Id && s.EndedAt == null).ToListAsync(cancellationToken))
        {
            session.End(SessionEndReason.AccountDeleted, now);
        }

        // One SaveChanges = one transaction: the anonymized user, the ended sessions and the UserDeleted outbox event
        // are stored together, so a failure can't leave a deleted account that can still refresh its tokens.
        await db.SaveChangesAsync(cancellationToken);

        if (photo is not null)
        {
            await files.DeleteAsync(PhotoEndpoints.Container, photo, cancellationToken);
        }

        return TypedResults.NoContent();
    }
}
