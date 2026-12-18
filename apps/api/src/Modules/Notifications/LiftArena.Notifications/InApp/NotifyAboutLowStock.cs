using LiftArena.Notifications.Domain;
using LiftArena.Sales.Contracts;
using LiftArena.SharedKernel.Messaging;
using LiftArena.Tenancy.Contracts;

namespace LiftArena.Notifications.InApp;

/// <summary>A product ran low (#50): the Owners and the Managers of that location hear about it (push, can be turned off).</summary>
internal sealed class NotifyAboutLowStock(NotificationWriter writer, ITenancyApi tenancy) : IDomainEventHandler<LowStockReached>
{
    public async Task HandleAsync(LowStockReached e, CancellationToken ct)
    {
        var owners = await tenancy.GetAudienceAsync(new TenancyAudience(Roles: ["Owner"]), ct);
        var managers = await tenancy.GetAudienceAsync(new TenancyAudience(Roles: ["Manager"], LocationIds: [e.LocationId]), ct);
        var location = await tenancy.GetLocationNameAsync(e.GymId, e.LocationId, ct) ?? "";
        var values = new Dictionary<string, string> { ["product"] = e.ProductName, ["count"] = e.Quantity.ToString(System.Globalization.CultureInfo.InvariantCulture), ["location"] = location };
        foreach (var person in owners.Union(managers))
        {
            await writer.NotifyAsync(e.GymId, person, "low_stock", NotificationCategory.Stock, $"low_stock:{e.ProductId}:{e.LocationId}:{e.OccurredAt.UtcTicks}", values, "stock", ct);
        }
    }
}
