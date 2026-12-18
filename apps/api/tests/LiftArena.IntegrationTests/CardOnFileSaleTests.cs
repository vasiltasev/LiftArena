using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LiftArena.Billing.Payments.Stripe;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.IntegrationTests;

/// <summary>#204: the till charges a member's card saved with the gym in Stripe (off-session), and refunds go back to it.</summary>
public sealed class CardOnFileSaleTests(DatabaseFixture fixture) : IAsyncLifetime
{
    private readonly FakeStripe _stripe = new();
    private readonly CheckInWorld _world = new(fixture);
    private WebApplicationFactory<Program> _api = null!;

    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _api = fixture.Api.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Stripe:SecretKey", "sk_test_fake");
            builder.UseSetting("Stripe:PublishableKey", "pk_test_fake");
            builder.ConfigureTestServices(services => services.AddSingleton<IStripeGateway>(_stripe));
        });
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => _api.DisposeAsync();

    [Fact]
    public async Task The_desk_charges_the_members_saved_card_once_and_a_refund_goes_back_to_it()
    {
        var gym = await _world.DeskAsync(Ct);
        var ownerUser = await _world.AccountAsync(Ct);
        await TestData.AddUserToGymAsync(Admin, gym.Gym, ownerUser, "Active", null, "Owner");
        var desk = Client(gym.DeskUserId);
        var owner = Client(ownerUser);
        var water = await IdAsync(owner, Url(gym, "products"), new { name = "Water 0.5 l", price = Mkd(60), trackStock = true, lowStockThreshold = 0 });
        await owner.PostAsJsonAsync(Url(gym, "stock-movements"), new { productId = water, locationId = gym.Location, delta = 10, reason = "Delivery" }, Ct);
        object Basket(Guid? member) => new { locationId = gym.Location, gymUserId = member, lines = new[] { new { productId = water, quantity = 2 } }, method = "CardOnFile" };

        (await Sell(desk, gym, Basket(null))).ShouldBeProblem(HttpStatusCode.BadRequest, "sales.member_required");
        (await Sell(desk, gym, Basket(gym.MemberGymUserId))).ShouldBeProblem(HttpStatusCode.Conflict, "sales.card_payments_unavailable");

        await TestData.ExecuteAsync(Admin,
            "INSERT INTO billing.gym_payment_accounts (gym_id, stripe_account_ref, charges_enabled, payouts_enabled, details_submitted, created_at, updated_at) VALUES ($1, $2, true, true, true, now(), now())",
            gym.Gym, $"acct_{gym.Gym:N}");
        (await Sell(desk, gym, Basket(gym.MemberGymUserId))).ShouldBeProblem(HttpStatusCode.Conflict, "sales.no_saved_card"); // never paid by card here

        var customer = $"cus_{gym.MemberGymUserId:N}";
        await TestData.ExecuteAsync(Admin,
            "INSERT INTO billing.stripe_customers (gym_id, gym_user_id, customer_ref, created_at, updated_at) VALUES ($1, $2, $3, now(), now())",
            gym.Gym, gym.MemberGymUserId, customer);
        (await Sell(desk, gym, Basket(gym.MemberGymUserId))).ShouldBeProblem(HttpStatusCode.Conflict, "sales.no_saved_card"); // a customer, but no card

        _stripe.CustomersWithCards[customer] = true;
        _stripe.DecliningCustomers[customer] = true;
        (await Sell(desk, gym, Basket(gym.MemberGymUserId))).ShouldBeProblem(HttpStatusCode.Conflict, "sales.card_declined");
        (await StockAsync(gym, water)).ShouldBe(10, "a refused card sells nothing");

        // Charged once, even when the desk's request is retried with the same Idempotency-Key.
        _stripe.DecliningCustomers.Clear();
        var key = Guid.NewGuid().ToString();
        var sold = await Sell(desk, gym, Basket(gym.MemberGymUserId), key);
        sold.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await Sell(desk, gym, Basket(gym.MemberGymUserId), key)).StatusCode.ShouldBe(HttpStatusCode.Created);
        var sale = await sold.Content.ReadFromJsonAsync<JsonElement>(Ct);
        sale.GetProperty("method").GetString().ShouldBe("CardOnFile");
        var charge = _stripe.OffSessionCharges.ShouldHaveSingleItem();
        charge.Value.Customer.ShouldBe(customer);
        charge.Value.Amount.ShouldBe(120_00);
        charge.Value.Metadata["purchase"].ShouldBe("desk_sale");
        (await StockAsync(gym, water)).ShouldBe(8);

        // The member sees it under purchases; it isn't cash, so no drawer is needed for the sale or its refund.
        var mine = await Client(gym.MemberUserId).GetFromJsonAsync<JsonElement>(Url(gym, "me/purchases"), Ct);
        mine.EnumerateArray().Single().GetProperty("method").GetString().ShouldBe("CardOnFile");

        var saleId = sale.GetProperty("id").GetGuid();
        (await owner.PostAsync(Url(gym, $"sales/{saleId}/refund"), null, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var refund = _stripe.Refunds.ShouldHaveSingleItem();
        refund.Intent.ShouldBe($"pi_{charge.Key}");
        refund.Amount.ShouldBe(120_00);
        (await StockAsync(gym, water)).ShouldBe(10);
    }

    private HttpClient Client(Guid userId)
    {
        var client = _api.CreateClient();
        client.DefaultRequestHeaders.Add(TestLogin.Header, userId.ToString());
        return client;
    }

    private Task<HttpResponseMessage> Sell(HttpClient client, CheckInWorld.Desk gym, object body, string? key = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Url(gym, "sales")) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        return client.SendAsync(request, Ct);
    }

    private async Task<int> StockAsync(CheckInWorld.Desk gym, Guid product) =>
        (int)await TestData.ScalarAsync<long>(Admin, "SELECT coalesce(sum(delta), 0) FROM sales.stock_movements WHERE product_id = $1 AND location_id = $2", product, gym.Location);

    private static object Mkd(long denars) => new { amount = denars * 100, currency = "MKD" };

    private static string Url(CheckInWorld.Desk gym, string path) => $"/api/v1/gyms/{gym.Gym}/{path}";

    private static async Task<Guid> IdAsync(HttpClient client, string url, object body)
    {
        var response = await client.PostAsJsonAsync(url, body, TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("id").GetGuid();
    }
}
