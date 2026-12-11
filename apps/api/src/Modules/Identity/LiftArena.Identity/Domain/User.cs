using LiftArena.Identity.Contracts;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Identity.Domain;

internal enum Gender
{
    Male,
    Female,
    Other,
    PreferNotToSay,
}

/// <summary>
/// A person, global across gyms (one login; their presence at a gym is Tenancy's GymUser). The ERD's fields plus the
/// few ASP.NET Core Identity needs (normalized email, security stamp). An Entity like any other, so it gets
/// UUID v7, audit columns, xmin concurrency and outbox events, which the stock IdentityUser tables would bypass.
/// </summary>
internal sealed class User : Entity, IVersioned, INotTenantScoped
{
    private User(string email, string firstName, string lastName, string phoneNumber, DateOnly dateOfBirth, Gender gender, string preferredLanguage)
    {
        Email = email;
        NormalizedEmail = email.ToUpperInvariant();
        FirstName = firstName;
        LastName = lastName;
        PhoneNumber = phoneNumber;
        DateOfBirth = dateOfBirth;
        Gender = gender;
        PreferredLanguage = preferredLanguage;
    }

    public string Email { get; private set; }

    /// <summary>Upper-case email for case-insensitive lookups (unique index); maintained by UserManager.</summary>
    public string NormalizedEmail { get; private set; }

    public bool EmailConfirmed { get; private set; }

    public string? PasswordHash { get; private set; }

    /// <summary>Changes when credentials change; confirm / reset tokens include it, so old tokens stop working.</summary>
    public string? SecurityStamp { get; private set; }

    public string FirstName { get; private set; }

    public string LastName { get; private set; }

    /// <summary>E.164, e.g. +38970123456 (so the gym can reach the person).</summary>
    public string PhoneNumber { get; private set; }

    /// <summary>Under 18 → a guardian signs the waiver (Module 6).</summary>
    public DateOnly DateOfBirth { get; private set; }

    public Gender Gender { get; private set; }

    /// <summary>Required for members (checked when joining a gym, #27), optional for staff.</summary>
    public string? EmergencyContactName { get; private set; }

    public string? EmergencyContactPhone { get; private set; }

    /// <summary>"mk" or "en": emails and push use it.</summary>
    public string PreferredLanguage { get; private set; }

    /// <summary>
    /// File name of the photo in the private "profile-photos" container (not a URL: read links are short-lived and made
    /// when the photo is shown).
    /// </summary>
    public string? ProfilePhotoBlob { get; private set; }

    /// <summary>Set when the account was deleted: personal data is anonymized, the row stays for history (CLAUDE.md).</summary>
    public DateTimeOffset? DeletedAt { get; private set; }

    public bool IsPlatformAdmin { get; private set; }

    public uint Version { get; private set; }

    /// <summary>Self-registration: the account exists but can't log in until the email is confirmed.</summary>
    public static User Register(
        string email, string firstName, string lastName, string phoneNumber, DateOnly dateOfBirth, Gender gender,
        string preferredLanguage, string? emergencyContactName, string? emergencyContactPhone, DateTimeOffset now)
    {
        var user = new User(email, firstName, lastName, phoneNumber, dateOfBirth, gender, preferredLanguage)
        {
            EmergencyContactName = emergencyContactName,
            EmergencyContactPhone = emergencyContactPhone,
        };

        user.Raise(new UserRegistered(user.Id, now));
        user.Raise(new ConfirmationRequested(user.Id, now)); // the confirmation email goes out through the outbox
        return user;
    }

    /// <summary>Development demo accounts: already confirmed, no emails.</summary>
    /// <summary>
    /// An account created from a link sent to its address (e.g. a staff invitation): opening it proved the person owns
    /// the inbox, so no separate confirmation email is sent.
    /// </summary>
    public static User RegisterConfirmed(
        string email, string firstName, string lastName, string phoneNumber, DateOnly dateOfBirth, Gender gender,
        string preferredLanguage, string? emergencyContactName, string? emergencyContactPhone, DateTimeOffset now)
    {
        var user = new User(email, firstName, lastName, phoneNumber, dateOfBirth, gender, preferredLanguage)
        {
            EmergencyContactName = emergencyContactName,
            EmergencyContactPhone = emergencyContactPhone,
            EmailConfirmed = true,
        };

        user.Raise(new UserRegistered(user.Id, now));
        return user;
    }

    public static User CreateConfirmed(string email, string firstName, string lastName, bool isPlatformAdmin) =>
        new(email, firstName, lastName, "+38970000000", new DateOnly(1990, 1, 1), Gender.PreferNotToSay, "mk")
        {
            EmailConfirmed = true,
            IsPlatformAdmin = isPlatformAdmin,
        };

    public void RequestConfirmationEmail(DateTimeOffset now) => Raise(new ConfirmationRequested(Id, now));

    /// <summary>Profile edits: null leaves a field as it is; emergency contact can be cleared with an empty string.</summary>
    public void UpdateProfile(
        string? firstName, string? lastName, string? phoneNumber, DateOnly? dateOfBirth, Gender? gender,
        string? preferredLanguage, string? emergencyContactName, string? emergencyContactPhone)
    {
        FirstName = firstName?.Trim() ?? FirstName;
        LastName = lastName?.Trim() ?? LastName;
        PhoneNumber = phoneNumber ?? PhoneNumber;
        DateOfBirth = dateOfBirth ?? DateOfBirth;
        Gender = gender ?? Gender;
        PreferredLanguage = preferredLanguage ?? PreferredLanguage;
        EmergencyContactName = emergencyContactName is null ? EmergencyContactName : NullIfEmpty(emergencyContactName.Trim());
        EmergencyContactPhone = emergencyContactPhone is null ? EmergencyContactPhone : NullIfEmpty(emergencyContactPhone);
    }

    /// <summary>Sets (or removes) the photo; returns the previous file so it can be deleted.</summary>
    public string? ReplacePhoto(string? blob)
    {
        var previous = ProfilePhotoBlob;
        ProfilePhotoBlob = blob;
        return previous;
    }

    /// <summary>
    /// Account deletion: personal data is overwritten, the row (and its ID, referenced by payments, check-ins, workouts)
    /// stays. Nobody can log in to it or email it any more. Other modules clean up their own data on UserDeleted.
    /// </summary>
    public void Anonymize(DateTimeOffset now)
    {
        Email = $"deleted-{Id:N}@deleted.invalid"; // .invalid is reserved: it can never receive mail
        NormalizedEmail = Email.ToUpperInvariant();
        EmailConfirmed = false;
        PasswordHash = null;
        SecurityStamp = Guid.NewGuid().ToString("N"); // outstanding confirm / reset links stop working
        FirstName = "Deleted";
        LastName = "user";
        PhoneNumber = "+00000000000";
        DateOfBirth = new DateOnly(1900, 1, 1);
        Gender = Gender.PreferNotToSay;
        EmergencyContactName = null;
        EmergencyContactPhone = null;
        ProfilePhotoBlob = null;
        IsPlatformAdmin = false;
        DeletedAt = now;
        Raise(new UserDeleted(Id, now));
    }

    private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;

    public void RequestPasswordReset(DateTimeOffset now) => Raise(new PasswordResetRequested(Id, now));

    /// <summary>Someone tried to register with this (confirmed) address: its owner is told by email.</summary>
    public void ReportRegistrationAttempt(DateTimeOffset now) => Raise(new RegistrationAttempted(Id, now));

    // Used by UserStore (ASP.NET Core Identity's persistence interface); not business methods.
    internal void SetEmail(string email) => Email = email;

    internal void SetNormalizedEmail(string? normalized) => NormalizedEmail = normalized ?? Email.ToUpperInvariant();

    internal void SetEmailConfirmed(bool confirmed) => EmailConfirmed = confirmed;

    internal void SetPasswordHash(string? hash) => PasswordHash = hash;

    internal void SetSecurityStamp(string stamp) => SecurityStamp = stamp;
}

/// <summary>Internal events: Identity's own handlers turn them into emails (tokens are created then, never stored).</summary>
[EventName("identity.confirmation_requested")]
internal sealed record ConfirmationRequested(Guid UserId, DateTimeOffset OccurredAt) : IDomainEvent;

[EventName("identity.password_reset_requested")]
internal sealed record PasswordResetRequested(Guid UserId, DateTimeOffset OccurredAt) : IDomainEvent;

[EventName("identity.registration_attempted")]
internal sealed record RegistrationAttempted(Guid UserId, DateTimeOffset OccurredAt) : IDomainEvent;
