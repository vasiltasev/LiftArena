using LiftArena.Billing.Contracts;
using LiftArena.Billing.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Billing;

internal sealed class BillingApi(BillingDbContext db) : IBillingApi
{
    /// <summary>Called inside the gym's own request (the onboarding checklist), so row-level security already shows its rows.</summary>
    public Task<bool> HasActiveOffersAsync(Guid gymId, CancellationToken cancellationToken) =>
        db.Plans.IgnoreQueryFilters().AnyAsync(p => p.GymId == gymId && p.IsActive, cancellationToken);
}
