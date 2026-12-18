using LiftArena.Sales.Contracts;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Sales.Domain;

internal sealed class ProductCategory : Entity, ITenantScoped
{
    private ProductCategory(Guid gymId, string name)
    {
        GymId = gymId;
        Name = name;
    }

    public Guid GymId { get; private set; }

    public string Name { get; private set; }

    public bool IsActive { get; private set; } = true;

    public static ProductCategory Create(Guid gymId, string name) => new(gymId, name.Trim());

    public void Change(string name, bool isActive)
    {
        Name = name.Trim();
        IsActive = isActive;
    }
}

/// <summary>Something the desk sells (#50): a drink, a protein bar, a towel rental. The price is copied onto each sale line.</summary>
internal sealed class Product : Entity, ITenantScoped
{
    private Product(Guid gymId) => GymId = gymId;

    public Guid GymId { get; private set; }

    public Guid? CategoryId { get; private set; }

    public string Name { get; private set; } = "";

    public Money Price { get; private set; }

    /// <summary>Rentals and services (towel, locker) aren't counted; goods are.</summary>
    public bool TrackStock { get; private set; }

    /// <summary>At or below this many at a location, the managers are told.</summary>
    public int? LowStockThreshold { get; private set; }

    public bool IsActive { get; private set; } = true;

    public static Product Create(Guid gymId, ProductDetails details)
    {
        var product = new Product(gymId);
        product.Change(details);
        return product;
    }

    public void Change(ProductDetails details)
    {
        CategoryId = details.CategoryId;
        Name = details.Name.Trim();
        Price = details.Price;
        TrackStock = details.TrackStock;
        LowStockThreshold = details.TrackStock ? details.LowStockThreshold : null;
        IsActive = details.IsActive;
    }
}

internal sealed record ProductDetails(Guid? CategoryId, string Name, Money Price, bool TrackStock, int? LowStockThreshold, bool IsActive = true);

internal enum StockReason
{
    Delivery,
    Sale,
    Return,
    Damaged,
    Correction,
}

/// <summary>
/// One change of stock at a location (#50). Stock is the sum of these rows, never a number that gets overwritten: every
/// delivery, sale, return, damaged item and correction stays visible, with who recorded it.
/// </summary>
internal sealed class StockMovement : Entity, ITenantScoped
{
    private StockMovement(Guid gymId, Guid productId, Guid locationId, int delta, StockReason reason)
    {
        GymId = gymId;
        ProductId = productId;
        LocationId = locationId;
        Delta = delta;
        Reason = reason;
    }

    public Guid GymId { get; private set; }

    public Guid ProductId { get; private set; }

    public Guid LocationId { get; private set; }

    public int Delta { get; private set; }

    public StockReason Reason { get; private set; }

    public Guid? SaleId { get; private set; }

    public string? Note { get; private set; }

    public Guid? CreatedByGymUserId { get; private set; }

    public static StockMovement Record(Guid gymId, Guid productId, Guid locationId, int delta, StockReason reason, Guid? by, string? note = null, Guid? saleId = null) =>
        new(gymId, productId, locationId, delta, reason) { CreatedByGymUserId = by, Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(), SaleId = saleId };

    /// <summary>Called when this movement takes the stock from above the threshold to at or below it.</summary>
    public void LowStock(string productName, int quantity, DateTimeOffset now) =>
        Raise(new LowStockReached(GymId, LocationId, ProductId, productName, quantity, now));
}

internal static class SalesErrors
{
    public static readonly Error ProductNotFound = Error.NotFound("sales.product_not_found", "No such product at this gym.");

    public static readonly Error CategoryNotFound = Error.NotFound("sales.category_not_found", "No such product category at this gym.");

    public static readonly Error LocationNotFound = Error.NotFound("sales.location_not_found", "No such open location at this gym.");

    /// <summary>Front desk records deliveries only; damaged items and corrections are for Owners and Managers.</summary>
    public static readonly Error MovementNotAllowed = Error.Forbidden("sales.movement_not_allowed", "Only managers record damaged items and corrections.");

    public static readonly Error NotTracked = Error.Conflict("sales.not_tracked", "This product's stock isn't counted.");

    public static readonly Error SaleNotFound = Error.NotFound("sales.sale_not_found", "No such sale at this gym.");

    public static readonly Error AlreadyRefunded = Error.Conflict("sales.already_refunded", "This sale was already refunded.");

    /// <summary>Cash needs an open drawer at the location (to count it at the end of the shift).</summary>
    public static readonly Error DrawerClosed = Error.Conflict("sales.drawer_closed", "Open the cash drawer first.");

    public static readonly Error DrawerAlreadyOpen = Error.Conflict("sales.drawer_already_open", "The cash drawer here is already open.");

    public static readonly Error DrawerNotFound = Error.NotFound("sales.drawer_not_found", "No open cash drawer like that.");

    public static readonly Error MemberNotFound = Error.NotFound("sales.member_not_found", "No such member at this gym.");

    /// <summary>A saved card belongs to a member; a walk-in pays cash or with the gym's terminal.</summary>
    public static readonly Error MemberRequired = Error.Validation("sales.member_required", "Choose the member whose saved card pays.");

    public static readonly Error CardPaymentsUnavailable = Error.Conflict("sales.card_payments_unavailable", "This gym doesn't take card payments through LiftArena yet.");

    public static readonly Error NoSavedCard = Error.Conflict("sales.no_saved_card", "This member has no card saved with the gym. Use cash or the card terminal.");

    public static readonly Error CardDeclined = Error.Conflict("sales.card_declined", "The saved card was declined. Use cash or the card terminal.");
}
