using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LiftArena.SharedKernel.Auditing;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Tenancy;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.IntegrationTests;

/// <summary>#50–#52: products, the stock ledger, sales and the cash drawer.</summary>
public class SalesTests(DatabaseFixture fixture)
{
    private readonly CheckInWorld _world = new(fixture);

    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Managers_keep_products_the_desk_records_deliveries_and_stock_is_a_ledger_that_warns_once_when_low()
    {
        var w = await WorldAsync();
        var drinks = await IdAsync(w.Owner, Url(w, "product-categories"), new { name = "Drinks" });
        var water = await IdAsync(w.Owner, Url(w, "products"), new { categoryId = drinks, name = "Water 0.5 l", price = Mkd(60), trackStock = true, lowStockThreshold = 3 });
        await IdAsync(w.Owner, Url(w, "products"), new { name = "Towel rental", price = Mkd(100), trackStock = false });
        (await w.Desk.PostAsJsonAsync(Url(w, "products"), new { name = "Bar", price = Mkd(150), trackStock = true }, Ct)).ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");
        (await w.Desk.GetFromJsonAsync<JsonElement>(Url(w, "products"), Ct)).GetArrayLength().ShouldBe(2);

        (await Move(w.Desk, w, water, 5, "Delivery")).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await Move(w.Desk, w, water, -1, "Damaged")).ShouldBeProblem(HttpStatusCode.Forbidden, "sales.movement_not_allowed");
        (await Move(w.Owner, w, water, 1, "Damaged")).ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");
        var damaged = await (await Move(w.Owner, w, water, -2, "Damaged")).Content.ReadFromJsonAsync<JsonElement>(Ct);
        damaged.GetProperty("quantity").GetInt32().ShouldBe(3);
        damaged.GetProperty("low").GetBoolean().ShouldBeTrue();
        await Move(w.Owner, w, water, -1, "Correction");

        var stock = await w.Desk.GetFromJsonAsync<JsonElement>(Url(w, $"stock?locationId={w.Location}"), Ct);
        stock.EnumerateArray().Select(r => $"{r.GetProperty("name").GetString()} {r.GetProperty("quantity").GetInt32()}").ShouldBe(["Water 0.5 l 2"], "rentals aren't counted");
        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM sales.outbox_messages WHERE tenant_gym_id = $1 AND type = 'sales.low_stock'", w.Gym))
            .ShouldBe(1, "told once when it dropped to 3, not again at 2");

        // The low-stock notice goes to the Owner.
        using (var scope = fixture.Api.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<TenantContext>().SelectGym(w.Gym);
            var payload = await TestData.ScalarAsync<string>(Admin, "SELECT payload::text FROM sales.outbox_messages WHERE tenant_gym_id = $1 AND type = 'sales.low_stock'", w.Gym);
            var e = JsonSerializer.Deserialize<LiftArena.Sales.Contracts.LowStockReached>(payload, JsonSerializerOptions.Web)!;
            foreach (var handler in scope.ServiceProvider.GetServices<IDomainEventHandler<LiftArena.Sales.Contracts.LowStockReached>>())
            {
                await handler.HandleAsync(e, Ct);
            }
        }

        (await TestData.ScalarAsync<string>(Admin, "SELECT title FROM notifications.notifications WHERE user_id = $1 AND type = 'low_stock'", w.OwnerUserId)).ShouldBe("Low stock: Water 0.5 l");

        // A price change is audited.
        (await w.Owner.PutAsJsonAsync(Url(w, $"products/{water}"), new { categoryId = drinks, name = "Water 0.5 l", price = Mkd(70), trackStock = true, lowStockThreshold = 3 }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        var entry = await AuditTrail.SingleAsync(Admin, w.Gym, AuditActions.ProductChanged);
        entry.Before!.Value.GetProperty("price").GetProperty("amount").GetInt64().ShouldBe(60_00);
        entry.After!.Value.GetProperty("price").GetProperty("amount").GetInt64().ShouldBe(70_00);
    }

    [Fact]
    public async Task The_desk_sells_for_cash_into_the_open_drawer_managers_refund_and_closing_shows_the_difference()
    {
        var w = await WorldAsync();
        var water = await IdAsync(w.Owner, Url(w, "products"), new { name = "Water 0.5 l", price = Mkd(60), trackStock = true, lowStockThreshold = 1 });
        var towel = await IdAsync(w.Owner, Url(w, "products"), new { name = "Towel rental", price = Mkd(100), trackStock = false });
        await Move(w.Desk, w, water, 10, "Delivery");
        object Basket(int waters, Guid? member = null, string method = "Cash") =>
            new { locationId = w.Location, gymUserId = member, lines = new[] { new { productId = water, quantity = waters }, new { productId = towel, quantity = 1 } }, method };

        (await Sell(w.Desk, w, Basket(2))).ShouldBeProblem(HttpStatusCode.Conflict, "sales.drawer_closed");
        var opened = await PostAsync(w.Desk, Url(w, "cash-drawers"), new { locationId = w.Location, openingCash = Mkd(1000) }, HttpStatusCode.Created);
        (await w.Desk.PostAsJsonAsync(Url(w, "cash-drawers"), new { locationId = w.Location, openingCash = Mkd(500) }, Ct)).ShouldBeProblem(HttpStatusCode.Conflict, "sales.drawer_already_open");

        // A walk-in pays cash; the same Idempotency-Key sells once.
        var key = Guid.NewGuid().ToString();
        var cash = await (await Sell(w.Desk, w, Basket(2), key)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        (await Sell(w.Desk, w, Basket(2), key)).StatusCode.ShouldBe(HttpStatusCode.Created);
        cash.GetProperty("total").GetProperty("amount").GetInt64().ShouldBe(220_00, "2 × 60 + 100");
        cash.GetProperty("fiscal").GetBoolean().ShouldBeFalse();
        (await TestData.ScalarAsync<long>(Admin, "SELECT count(*) FROM sales.sales WHERE gym_id = $1", w.Gym)).ShouldBe(1);

        // A member pays at the gym's own terminal and sees it in their purchases.
        await Sell(w.Desk, w, Basket(1, w.MemberGymUserId, "Card"));
        (await _world.Client(w.MemberUserId).GetFromJsonAsync<JsonElement>(Url(w, "me/purchases"), Ct)).GetArrayLength().ShouldBe(1);
        (await StockAsync(w, water)).ShouldBe(7, "10 − 2 − 1");

        // Refund: managers only, once; the water goes back on the shelf and the cash out of the drawer.
        var saleId = cash.GetProperty("id").GetGuid();
        (await w.Desk.PostAsync(new Uri(Url(w, $"sales/{saleId}/refund"), UriKind.Relative), null, Ct)).ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");
        (await PostAsync(w.Owner, Url(w, $"sales/{saleId}/refund"), new { }, HttpStatusCode.OK)).GetProperty("status").GetString().ShouldBe("Refunded");
        (await w.Owner.PostAsync(new Uri(Url(w, $"sales/{saleId}/refund"), UriKind.Relative), null, Ct)).ShouldBeProblem(HttpStatusCode.Conflict, "sales.already_refunded");
        (await StockAsync(w, water)).ShouldBe(9);
        (await AuditTrail.SingleAsync(Admin, w.Gym, AuditActions.SaleRefunded)).LocationId.ShouldBe(w.Location);

        // Closing: expected = 1000 + 220 cash − 220 refunded = 1000; counted 990 → 10 short.
        var current = await w.Desk.GetFromJsonAsync<JsonElement>(Url(w, $"cash-drawers/current?locationId={w.Location}"), Ct);
        current.GetProperty("expectedCash").GetProperty("amount").GetInt64().ShouldBe(1000_00);
        var closed = await PostAsync(w.Desk, Url(w, $"cash-drawers/{opened.GetProperty("id").GetGuid()}/close"), new { countedCash = Mkd(990), notes = "Coins short" }, HttpStatusCode.OK);
        closed.GetProperty("difference").GetProperty("amount").GetInt64().ShouldBe(-10_00);
        (await w.Desk.GetAsync(new Uri(Url(w, $"cash-drawers/current?locationId={w.Location}"), UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await w.Desk.GetAsync(new Uri(Url(w, "cash-drawers"), UriKind.Relative), Ct)).ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");
        (await w.Owner.GetFromJsonAsync<JsonElement>(Url(w, "cash-drawers"), Ct))[0].GetProperty("notes").GetString().ShouldBe("Coins short");
    }

    private Task<HttpResponseMessage> Sell(HttpClient client, World w, object body, string? key = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Url(w, "sales")) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        return client.SendAsync(request, Ct);
    }

    private async Task<JsonElement> PostAsync(HttpClient client, string url, object body, HttpStatusCode expected)
    {
        var response = await client.PostAsJsonAsync(url, body, Ct);
        response.StatusCode.ShouldBe(expected, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private async Task<int> StockAsync(World w, Guid product) =>
        (await w.Owner.GetFromJsonAsync<JsonElement>(Url(w, $"stock?locationId={w.Location}"), Ct)).EnumerateArray()
            .Single(r => r.GetProperty("productId").GetGuid() == product).GetProperty("quantity").GetInt32();

    private sealed record World(Guid Gym, Guid Location, HttpClient Owner, Guid OwnerUserId, HttpClient Desk, Guid DeskGymUserId, Guid MemberGymUserId, Guid MemberUserId);

    private async Task<World> WorldAsync()
    {
        var desk = await _world.DeskAsync(Ct);
        var ownerUser = await _world.AccountAsync(Ct);
        await TestData.AddUserToGymAsync(Admin, desk.Gym, ownerUser, "Active", null, "Owner");
        return new World(desk.Gym, desk.Location, fixture.Api.ClientFor(ownerUser), ownerUser, _world.Client(desk.DeskUserId), desk.DeskGymUserId, desk.MemberGymUserId, desk.MemberUserId);
    }

    private static object Mkd(long denars) => new { amount = denars * 100, currency = "MKD" };

    private static string Url(World w, string path) => $"/api/v1/gyms/{w.Gym}/{path}";

    private Task<HttpResponseMessage> Move(HttpClient client, World w, Guid product, int delta, string reason) =>
        client.PostAsJsonAsync(Url(w, "stock-movements"), new { productId = product, locationId = w.Location, delta, reason }, Ct);

    private async Task<Guid> IdAsync(HttpClient client, string url, object body)
    {
        var response = await client.PostAsJsonAsync(url, body, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }
}
