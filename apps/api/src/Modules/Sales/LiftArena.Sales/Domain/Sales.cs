using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Sales.Domain;

/// <summary>
/// Cash into the drawer, the gym's own card terminal (recorded only: LiftArena doesn't touch the money), or the member's
/// card saved with the gym in Stripe, charged by Billing while they stand at the desk (#204).
/// </summary>
internal enum SaleMethod
{
    Cash,
    Card,
    CardOnFile,
}

internal enum SaleStatus
{
    Completed,
    Refunded,
}

/// <summary>
/// A sale at the front desk (#51, flow 11): lines with the price at that moment, one payment method, the drawer session for
/// cash. The sale, its stock movements and its lines are saved in one transaction. A walk-in has no member. Not a fiscal
/// receipt: in real life a gym also rings cash sales up on its certified fiscal register.
/// </summary>
internal sealed class Sale : Entity, ITenantScoped
{
    private readonly List<SaleLine> _lines = [];

    private Sale(Guid gymId, Guid locationId) => (GymId, LocationId) = (gymId, locationId);

    public Guid GymId { get; private set; }

    public Guid LocationId { get; private set; }

    /// <summary>The member who bought, or null for a walk-in.</summary>
    public Guid? GymUserId { get; private set; }

    public Guid SoldByGymUserId { get; private set; }

    public Guid? CashDrawerSessionId { get; private set; }

    /// <summary>Stripe's payment intent of a <see cref="SaleMethod.CardOnFile"/> sale (to refund it).</summary>
    public string? CardChargeRef { get; private set; }

    public SaleMethod Method { get; private set; }

    public Money Total { get; private set; }

    public SaleStatus Status { get; private set; } = SaleStatus.Completed;

    public DateTimeOffset? RefundedAt { get; private set; }

    /// <summary>The drawer the refund's cash came out of (it may be a later session than the sale's).</summary>
    public Guid? RefundDrawerSessionId { get; private set; }

    public IReadOnlyList<SaleLine> Lines => _lines;

    public static Sale Create(Guid gymId, Guid locationId, Guid? member, Guid soldBy, SaleMethod method, Guid? drawer, IEnumerable<(Product Product, int Quantity)> items)
    {
        var sale = new Sale(gymId, locationId) { GymUserId = member, SoldByGymUserId = soldBy, Method = method, CashDrawerSessionId = drawer };
        var currency = "MKD";
        foreach (var (product, quantity) in items)
        {
            sale._lines.Add(new SaleLine(gymId, sale.Id, product.Id, product.Name, quantity, product.Price));
            currency = product.Price.Currency;
        }

        sale.Total = new Money(sale._lines.Sum(l => l.LineTotal.Amount), currency);
        return sale;
    }

    public void PaidByCardOnFile(string chargeRef) => CardChargeRef = chargeRef;

    public void Refund(Guid? drawer, DateTimeOffset now)
    {
        Status = SaleStatus.Refunded;
        RefundedAt = now;
        RefundDrawerSessionId = drawer;
    }
}

/// <summary>One product on a sale, with its name and unit price copied at sale time (later price changes don't rewrite history).</summary>
internal sealed class SaleLine : Entity, ITenantScoped
{
    internal SaleLine(Guid gymId, Guid saleId, Guid productId, string productName, int quantity, Money unitPrice)
    {
        GymId = gymId;
        SaleId = saleId;
        ProductId = productId;
        ProductName = productName;
        Quantity = quantity;
        UnitPrice = unitPrice;
        LineTotal = new Money(unitPrice.Amount * quantity, unitPrice.Currency);
    }

    private SaleLine()
    {
        ProductName = "";
    }

    public Guid GymId { get; private set; }

    public Guid SaleId { get; private set; }

    public Guid ProductId { get; private set; }

    public string ProductName { get; private set; }

    public int Quantity { get; private set; }

    public Money UnitPrice { get; private set; }

    public Money LineTotal { get; private set; }
}

/// <summary>
/// A cash drawer shift at one location (#52): opened with the starting cash, closed by counting. Expected cash = opening
/// cash + cash sales − cash refunds in this session; the difference (counted − expected) shows a shortfall or surplus.
/// One open session per location (a partial unique index).
/// </summary>
internal sealed class CashDrawerSession : Entity, ITenantScoped
{
    private CashDrawerSession(Guid gymId, Guid locationId) => (GymId, LocationId) = (gymId, locationId);

    public Guid GymId { get; private set; }

    public Guid LocationId { get; private set; }

    public Guid OpenedByGymUserId { get; private set; }

    public DateTimeOffset OpenedAt { get; private set; }

    public Money OpeningCash { get; private set; }

    public Guid? ClosedByGymUserId { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    public Money ExpectedCash { get; private set; }

    public Money CountedCash { get; private set; }

    public Money Difference { get; private set; }

    public string? Notes { get; private set; }

    public bool IsOpen => ClosedAt is null;

    public static CashDrawerSession Open(Guid gymId, Guid locationId, Guid by, Money openingCash, DateTimeOffset now) => new(gymId, locationId)
    {
        OpenedByGymUserId = by, OpenedAt = now, OpeningCash = openingCash,
        ExpectedCash = Money.Zero(openingCash.Currency), CountedCash = Money.Zero(openingCash.Currency), Difference = Money.Zero(openingCash.Currency),
    };

    public void Close(Guid by, Money expected, Money counted, string? notes, DateTimeOffset now)
    {
        ClosedByGymUserId = by;
        ClosedAt = now;
        ExpectedCash = expected;
        CountedCash = counted;
        Difference = new Money(counted.Amount - expected.Amount, counted.Currency);
        Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
    }
}
