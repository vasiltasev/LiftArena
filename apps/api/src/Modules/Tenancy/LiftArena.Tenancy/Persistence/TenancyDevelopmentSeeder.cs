using LiftArena.Identity.Contracts;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.Tenancy.Domain;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Tenancy.Persistence;

/// <summary>
/// Two demo gyms for local development, and the demo people in them. Each part is added only if missing, so databases
/// seeded by earlier versions catch up. Runs after the Identity seeder (modules register in that order), which creates
/// the accounts. Full demo data comes in Phase 5.
/// </summary>
internal sealed class TenancyDevelopmentSeeder(TenancyDbContext db, IIdentityApi identity, TimeProvider clock) : IDevelopmentSeeder
{
    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        if (!await db.Gyms.AnyAsync(cancellationToken))
        {
            var now = clock.GetUtcNow();
            var ironPeak = Gym.StartTrial("iron-peak", "Iron Peak", "Strength and conditioning in the center of Skopje", Gym.SkopjeTimeZone, "mk", now);
            ironPeak.Activate();
            var zenFlow = Gym.StartTrial("zen-flow", "Zen Flow", "Yoga, pilates and strength in Karposh", Gym.SkopjeTimeZone, "en", now);

            db.Gyms.AddRange(ironPeak, zenFlow);
            await db.SaveChangesAsync(cancellationToken);
        }

        await AddMissingBrandingAsync(cancellationToken); // databases seeded before #23
        await AddMissingPeopleAsync(cancellationToken);   // databases seeded before #22
    }

    /// <summary>
    /// Ana owns Iron Peak and trains at Zen Flow as a member, so the gym switcher and the different roles per gym can be
    /// shown with one login. Elena owns Zen Flow.
    /// </summary>
    private async Task AddMissingPeopleAsync(CancellationToken cancellationToken)
    {
        (string Email, string Slug, GymRole Role)[] demo =
        [
            ("owner@ironpeak.local", "iron-peak", GymRole.Owner),
            ("owner@ironpeak.local", "zen-flow", GymRole.Member),
            ("owner@zenflow.local", "zen-flow", GymRole.Owner),
        ];

        var gyms = await db.Gyms.Where(g => g.Slug == "iron-peak" || g.Slug == "zen-flow").ToDictionaryAsync(g => g.Slug, cancellationToken);
        foreach (var (email, slug, role) in demo)
        {
            if (!gyms.TryGetValue(slug, out var gym) || await identity.FindUserIdByEmailAsync(email, cancellationToken) is not { } userId)
            {
                continue;
            }

            // Table owner: RLS doesn't apply, but the query filter still needs to be skipped explicitly.
            var gymUser = await db.GymUsers.IgnoreQueryFilters().Include(g => g.Roles)
                .FirstOrDefaultAsync(g => g.GymId == gym.Id && g.UserId == userId, cancellationToken);
            if (gymUser is null)
            {
                gymUser = GymUser.Join(gym.Id, userId, clock.GetUtcNow());
                db.GymUsers.Add(gymUser);
            }

            gymUser.AddRole(role);
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    /// <summary>DESIGN.md's demo brands: Iron Peak red on purpose (the brand must never look like "danger"), Zen Flow teal.</summary>
    private async Task AddMissingBrandingAsync(CancellationToken cancellationToken)
    {
        var demo = new Dictionary<string, (string Primary, string Secondary, string Accent, string Font)>
        {
            ["iron-peak"] = ("#B91C1C", "#1F2937", "#F59E0B", "Montserrat"),
            ["zen-flow"] = ("#0F766E", "#334155", "#F472B6", "Manrope"),
        };

        foreach (var gym in await db.Gyms.Where(g => demo.Keys.Contains(g.Slug)).ToListAsync(cancellationToken))
        {
            // Migrate mode runs as the table owner (RLS doesn't apply), but the query filter still needs the gym.
            if (!await db.Brandings.IgnoreQueryFilters().AnyAsync(b => b.GymId == gym.Id, cancellationToken))
            {
                var (primary, secondary, accent, font) = demo[gym.Slug];
                db.Brandings.Add(GymBranding.Create(gym.Id, primary, secondary, accent, font));
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
