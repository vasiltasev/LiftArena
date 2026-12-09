using LiftArena.Identity.Domain;
using LiftArena.SharedKernel.Persistence;
using Microsoft.AspNetCore.Identity;

namespace LiftArena.Identity.Persistence;

/// <summary>
/// Development only ("--mode migrate"): confirmed demo accounts so you can log in at once. The Tenancy seeder puts
/// them into the demo gyms (#22); the full demo data comes in Phase 5.
/// </summary>
internal sealed class IdentityDevelopmentSeeder(UserManager<User> users) : IDevelopmentSeeder
{
    public const string Password = "LiftArena-demo-1";

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        await EnsureAsync(User.CreateConfirmed("admin@liftarena.local", "Platform", "Admin", isPlatformAdmin: true));
        await EnsureAsync(User.CreateConfirmed("owner@ironpeak.local", "Ana", "Petrovska", isPlatformAdmin: false));
        await EnsureAsync(User.CreateConfirmed("owner@zenflow.local", "Elena", "Stojanovska", isPlatformAdmin: false));
    }

    private async Task EnsureAsync(User user)
    {
        if (await users.FindByEmailAsync(user.Email) is null)
        {
            var result = await users.CreateAsync(user, Password);
            if (!result.Succeeded)
            {
                throw new InvalidOperationException(string.Join(" ", result.Errors.Select(e => e.Description)));
            }
        }
    }
}
