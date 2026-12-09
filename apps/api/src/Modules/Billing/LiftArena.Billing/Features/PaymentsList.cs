using LiftArena.Billing.Domain;
using LiftArena.Billing.Persistence;
using LiftArena.Identity.Contracts;
using LiftArena.SharedKernel.Authorization;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.SharedKernel.Web;
using LiftArena.Tenancy.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Billing.Features;

/// <param name="MemberName">Whose payment ("" if the person deleted their account: the payment stays, anonymized).</param>
/// <param name="RecordedByName">Who took a cash / bank transfer payment.</param>
internal sealed record PaymentListItem(PaymentResponse Payment, string MemberName, string? RecordedByName);

internal sealed record PaymentPage(IReadOnlyList<PaymentListItem> Items, int Page, int PageSize, int TotalCount);

/// <summary>Payments for the desk (#33): newest first, by member and date range, in pages. Names come from Tenancy + Identity.</summary>
internal static class PaymentsListEndpoint
{
    public static void Map(RouteGroupBuilder gym) =>
        gym.MapGet("/payments", ListAsync).WithName("GetPayments").WithTags("Memberships")
            .WithSummary("Payments, newest first: ?gymUserId=&from=&to=&page=&pageSize=").RequirePermission(Permissions.PaymentsRecord);

    private static async Task<Ok<PaymentPage>> ListAsync(
        ITenantContext tenant, BillingDbContext db, ITenancyApi tenancy, IIdentityApi identity, CancellationToken cancellationToken,
        Guid? gymUserId = null, DateTimeOffset? from = null, DateTimeOffset? to = null, int page = 1, int pageSize = 25)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var query = db.Payments.AsNoTracking();
        if (gymUserId is { } who)
        {
            query = query.Where(p => p.GymUserId == who);
        }

        if (from is { } start)
        {
            query = query.Where(p => p.PaidAt >= start);
        }

        if (to is { } end)
        {
            query = query.Where(p => p.PaidAt < end);
        }

        var total = await query.CountAsync(cancellationToken);
        var payments = await query.OrderByDescending(p => p.PaidAt).ThenByDescending(p => p.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);

        var gymUserIds = payments.Select(p => p.GymUserId).Concat(payments.Select(p => p.RecordedByGymUserId).OfType<Guid>()).Distinct().ToList();
        var people = (await tenancy.GetGymUsersAsync(tenant.GymId!.Value, gymUserIds, cancellationToken)).ToDictionary(g => g.Id, g => g.UserId);
        var contacts = (await identity.GetContactsAsync([.. people.Values.Distinct()], cancellationToken)).ToDictionary(c => c.UserId);
        string? NameOf(Guid? id) =>
            id is { } gu && people.TryGetValue(gu, out var userId) && contacts.TryGetValue(userId, out var c) ? $"{c.FirstName} {c.LastName}" : null;

        return TypedResults.Ok(new PaymentPage(
            [.. payments.Select(p => new PaymentListItem(PaymentResponse.From(p), NameOf(p.GymUserId) ?? "", NameOf(p.RecordedByGymUserId)))],
            page, pageSize, total));
    }
}
