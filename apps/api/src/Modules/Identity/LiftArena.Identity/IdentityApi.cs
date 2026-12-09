using System.Text.Json;
using FluentValidation;
using LiftArena.Identity.Contracts;
using LiftArena.Identity.Domain;
using LiftArena.Identity.Features;
using Microsoft.AspNetCore.Identity;
using LiftArena.Identity.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Identity;

internal sealed class IdentityApi(IdentityModuleDbContext db, UserManager<User> users, IValidator<RegisterRequest> registerRules, TimeProvider clock)
    : IIdentityApi
{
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
