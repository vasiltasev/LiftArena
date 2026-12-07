using LiftArena.Identity.Contracts;
using LiftArena.Identity.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Identity;

internal sealed class IdentityApi(IdentityModuleDbContext db) : IIdentityApi
{
    public Task<UserContact?> GetContactAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new UserContact(u.Id, u.Email, u.FirstName, u.LastName, u.PreferredLanguage))
            .FirstOrDefaultAsync(cancellationToken);
}
