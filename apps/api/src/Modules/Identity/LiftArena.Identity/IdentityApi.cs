using System.Text.Json;
using FluentValidation;
using LiftArena.Identity.Contracts;
using LiftArena.Identity.Domain;
using LiftArena.Identity.Features;
using LiftArena.SharedKernel.Storage;
using Microsoft.AspNetCore.Identity;
using LiftArena.Identity.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Identity;

internal sealed class IdentityApi(
    IdentityModuleDbContext db, UserManager<User> users, IValidator<RegisterRequest> registerRules, IFileStorage files, TimeProvider clock)
    : IIdentityApi
{
    public async Task<int> CleanupAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        // An expired refresh token can't be used, so forgetting it changes nothing; replaced ones stay until then, so
        // reusing an old token is still caught while it could have worked.
        var tokens = await db.RefreshTokens.Where(t => t.ExpiresAt < now.AddDays(-1)).ExecuteDeleteAsync(cancellationToken);
        var keepSessions = now.AddDays(-90);
        var sessions = await db.Sessions
            .Where(s => (s.EndedAt != null && s.EndedAt < keepSessions) || s.ExpiresAt < keepSessions)
            .ExecuteDeleteAsync(cancellationToken);
        return tokens + sessions;
    }

    public async Task<PeoplePage> SearchPeopleAsync(
        IReadOnlyCollection<Guid> userIds, string? search, int page, int pageSize, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(userIds);
        var ids = userIds.ToArray(); // sent as one array parameter: WHERE id = ANY(@ids)
        var people = db.Users.AsNoTracking().Where(u => ids.Contains(u.Id));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = $"%{EscapeLike(search.Trim())}%";
            people = people.Where(u =>
                EF.Functions.ILike(u.FirstName + " " + u.LastName, pattern, @"\") || EF.Functions.ILike(u.Email, pattern, @"\")
                || EF.Functions.ILike(u.PhoneNumber, pattern, @"\"));
        }

        var total = await people.CountAsync(cancellationToken);
        var items = await people.OrderBy(u => u.LastName).ThenBy(u => u.FirstName).ThenBy(u => u.Id)
            .Skip((Math.Max(1, page) - 1) * pageSize).Take(pageSize)
            .Select(u => new PersonSummary(u.Id, u.FirstName, u.LastName, u.Email, u.PhoneNumber))
            .ToListAsync(cancellationToken);
        return new PeoplePage(items, total);
    }

    /// <summary>"%" and "_" typed by staff searching are letters, not wildcards; "\" escapes them.</summary>
    private static string EscapeLike(string text) => text.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");

    public async Task<PersonProfile?> GetProfileAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return null;
        }

        var photo = user.ProfilePhotoBlob is null
            ? null
            : (await files.CreateReadLinkAsync(PhotoEndpoints.Container, user.ProfilePhotoBlob, TimeSpan.FromMinutes(10), cancellationToken)).Url;
        return new PersonProfile(
            user.Id, user.FirstName, user.LastName, user.Email, user.PhoneNumber, user.DateOfBirth, user.Gender.ToString(), user.PreferredLanguage,
            user.EmergencyContactName, user.EmergencyContactPhone, photo);
    }

    public Task<UserContact?> GetContactAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new UserContact(u.Id, u.Email, u.FirstName, u.LastName, u.PreferredLanguage))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<UserContact>> GetContactsAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken) =>
        await db.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .Select(u => new UserContact(u.Id, u.Email, u.FirstName, u.LastName, u.PreferredLanguage))
            .ToListAsync(cancellationToken);

    public Task<bool> HasEmergencyContactAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Users.AsNoTracking().AnyAsync(
            u => u.Id == userId && u.EmergencyContactName != null && u.EmergencyContactPhone != null, cancellationToken);

    public IReadOnlyDictionary<string, string[]> ValidateNewAccount(NewAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);
        var result = registerRules.Validate(ToRegisterRequest(account));
        return result.Errors
            .GroupBy(e => JsonNamingPolicy.CamelCase.ConvertName(e.PropertyName))
            .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorCode).Distinct().ToArray());
    }

    public async Task<Guid?> CreateConfirmedAccountAsync(NewAccount account, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);
        var email = account.Email.Trim();
        if (await users.FindByEmailAsync(email) is not null)
        {
            return null;
        }

        var user = User.RegisterConfirmed(
            email, account.FirstName.Trim(), account.LastName.Trim(), account.PhoneNumber, account.DateOfBirth,
            Enum.Parse<Gender>(account.Gender), account.PreferredLanguage, account.EmergencyContactName?.Trim(),
            account.EmergencyContactPhone, clock.GetUtcNow());
        var result = await users.CreateAsync(user, account.Password);
        if (result.Succeeded)
        {
            return user.Id;
        }

        if (result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.DuplicateEmail)))
        {
            return null; // registered a moment ago by a parallel request
        }

        throw new InvalidOperationException(string.Join(" ", result.Errors.Select(e => e.Description)));
    }

    private static RegisterRequest ToRegisterRequest(NewAccount a) => new(
        a.Email, a.Password, a.FirstName, a.LastName, a.PhoneNumber, a.DateOfBirth, a.Gender, a.PreferredLanguage,
        a.EmergencyContactName, a.EmergencyContactPhone);

    public async Task<Guid?> FindUserIdByEmailAsync(string email, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(email);
        var normalized = email.Trim().ToUpperInvariant(); // the same normalisation as User
        return await db.Users.AsNoTracking()
            .Where(u => u.NormalizedEmail == normalized)
            .Select(u => (Guid?)u.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }
}
