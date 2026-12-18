using FluentValidation;
using LiftArena.Billing.Contracts;
using LiftArena.Sales.Domain;
using LiftArena.Sales.Persistence;
using LiftArena.SharedKernel.Auditing;
using LiftArena.SharedKernel.Authorization;
using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;
using LiftArena.SharedKernel.Web;
using LiftArena.Tenancy.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LiftArena.Sales.Features;

internal sealed record SaleLineRequest(Guid ProductId, int Quantity);

/// <param name="GymUserId">The member buying; empty for a walk-in.</param>
internal sealed record SaleRequest(Guid LocationId, Guid? GymUserId, IReadOnlyList<SaleLineRequest> Lines, SaleMethod Method);

internal sealed record ProductSaleLineResponse(Guid ProductId, string Name, int Quantity, Money UnitPrice, Money LineTotal);

/// <param name="Fiscal">Always false: shown on the receipt as "Не е фискална сметка / Not a fiscal receipt".</param>
internal sealed record ProductSaleResponse(
    Guid Id, Guid LocationId, Guid? GymUserId, SaleMethod Method, Money Total, SaleStatus Status, DateTimeOffset SoldAt, IReadOnlyList<ProductSaleLineResponse> Lines,
    bool Fiscal = false)
{
    public static ProductSaleResponse From(Sale s) => new(
        s.Id, s.LocationId, s.GymUserId, s.Method, s.Total, s.Status, s.CreatedAt,
        [.. s.Lines.Select(l => new ProductSaleLineResponse(l.ProductId, l.ProductName, l.Quantity, l.UnitPrice, l.LineTotal))]);
}

internal sealed record OpenDrawerRequest(Guid LocationId, Money OpeningCash);

internal sealed record CloseDrawerRequest(Money CountedCash, string? Notes);

/// <param name="ExpectedCash">So far (open) or at closing.</param>
internal sealed record DrawerResponse(
    Guid Id, Guid LocationId, DateTimeOffset OpenedAt, Money OpeningCash, Money CashSales, Money CashRefunds, Money ExpectedCash, DateTimeOffset? ClosedAt,
    Money? CountedCash, Money? Difference, string? Notes);

internal sealed class SaleValidator : AbstractValidator<SaleRequest>
{
    public SaleValidator()
    {
        RuleFor(r => r.Lines).NotEmpty().WithErrorCode("common.required");
        RuleForEach(r => r.Lines).Must(l => l.Quantity is >= 1 and <= 100).WithErrorCode("sales.quantity_invalid");
        RuleFor(r => r.Lines).Must(l => l is null || l.Select(x => x.ProductId).Distinct().Count() == l.Count).WithErrorCode("sales.quantity_invalid");
    }
}

internal sealed class OpenDrawerValidator : AbstractValidator<OpenDrawerRequest>
{
    public OpenDrawerValidator() => RuleFor(r => r.OpeningCash.Amount).GreaterThanOrEqualTo(0).WithErrorCode("sales.price_invalid");
}

internal sealed class CloseDrawerValidator : AbstractValidator<CloseDrawerRequest>
{
    public CloseDrawerValidator()
    {
        RuleFor(r => r.CountedCash.Amount).GreaterThanOrEqualTo(0).WithErrorCode("sales.price_invalid");
        RuleFor(r => r.Notes).MaximumLength(500).WithErrorCode("common.too_long");
    }
}

/// <summary>
/// Front desk sales and the cash drawer (#51, #52, flow 11). A sale writes its lines, a −quantity stock movement per
/// counted product and the payment in one transaction; cash goes into the location's open drawer. Owners and Managers
/// refund (stock returns, audited). The drawer is opened with the starting cash and closed by counting.
/// </summary>
internal static class SaleEndpoints
{
    public static void Map(RouteGroupBuilder gym)
    {
        gym.MapPost("/sales", SellAsync).WithName("CreateSale").WithTags("Sales").WithSummary("Sell at the desk: cash, the gym's terminal or the member's saved card (Idempotency-Key)")
            .WithValidation<SaleRequest>().WithIdempotency<SalesDbContext>().RequirePermission(Permissions.SalesUse)
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        gym.MapGet("/sales", ListAsync).WithName("GetSales").WithTags("Sales").WithSummary("Recent sales at a location, newest first")
            .RequirePermission(Permissions.SalesUse).ProducesProblem(StatusCodes.Status404NotFound);
        gym.MapPost("/sales/{id:guid}/refund", RefundAsync).WithName("RefundSale").WithTags("Sales")
            .WithSummary("Refund a sale: stock returns, cash comes out of the open drawer (Owner, Manager; audited)")
            .RequirePermission(Permissions.ProductsManage).ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        gym.MapGet("/me/purchases", MineAsync).WithName("GetMyPurchases").WithTags("Sales").WithSummary("What I bought at the desk")
            .RequirePermission(Permissions.OwnPlansRead);

        gym.MapGet("/cash-drawers/current", CurrentAsync).WithName("GetCurrentDrawer").WithTags("Sales")
            .WithSummary("The open cash drawer at a location (204 when closed)").RequirePermission(Permissions.SalesUse);
        gym.MapGet("/cash-drawers", ReportAsync).WithName("GetDrawerReport").WithTags("Sales")
            .WithSummary("Closed drawer shifts with their differences (Owner, Manager)").RequirePermission(Permissions.ProductsManage);
        gym.MapPost("/cash-drawers", OpenAsync).WithName("OpenDrawer").WithTags("Sales").WithSummary("Open the cash drawer with the starting cash")
            .WithValidation<OpenDrawerRequest>().RequirePermission(Permissions.SalesUse).ProducesProblem(StatusCodes.Status409Conflict);
        gym.MapPost("/cash-drawers/{id:guid}/close", CloseAsync).WithName("CloseDrawer").WithTags("Sales").WithSummary("Close the drawer by counting")
            .WithValidation<CloseDrawerRequest>().RequirePermission(Permissions.SalesUse).ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<bool> LocationOkAsync(Guid locationId, ITenantContext tenant, ITenancyApi tenancy, CancellationToken ct) =>
        tenant.CanActAt(locationId) && (await tenancy.GetActiveLocationIdsAsync(tenant.GymId!.Value, ct)).Contains(locationId);

    private static Task<CashDrawerSession?> OpenDrawerAsync(SalesDbContext db, Guid locationId, CancellationToken ct) =>
        db.Drawers.FirstOrDefaultAsync(d => d.LocationId == locationId && d.ClosedAt == null, ct);

    private static async Task<Results<Created<ProductSaleResponse>, ProblemHttpResult>> SellAsync(
        SaleRequest request, ITenantContext tenant, SalesDbContext db, ITenancyApi tenancy, IBillingApi billing, TimeProvider clock, CancellationToken cancellationToken)
    {
        var gymId = tenant.GymId!.Value;
        if (request.Method == SaleMethod.CardOnFile && request.GymUserId is null)
        {
            return SalesErrors.MemberRequired.ToProblem();
        }

        if (!await LocationOkAsync(request.LocationId, tenant, tenancy, cancellationToken))
        {
            return SalesErrors.LocationNotFound.ToProblem();
        }

        if (request.GymUserId is { } member && await tenancy.GetGymUserAsync(gymId, member, cancellationToken) is null)
        {
            return SalesErrors.MemberNotFound.ToProblem();
        }

        var ids = request.Lines.Select(l => l.ProductId).ToList();
        var products = await db.Products.Where(p => ids.Contains(p.Id) && p.IsActive).ToDictionaryAsync(p => p.Id, cancellationToken);
        if (products.Count != ids.Count)
        {
            return SalesErrors.ProductNotFound.ToProblem();
        }

        Guid? drawer = null;
        if (request.Method == SaleMethod.Cash)
        {
            if (await OpenDrawerAsync(db, request.LocationId, cancellationToken) is not { } open)
            {
                return SalesErrors.DrawerClosed.ToProblem();
            }

            drawer = open.Id;
        }

        var now = clock.GetUtcNow();
        var sale = Sale.Create(gymId, request.LocationId, request.GymUserId, tenant.GymUserId!.Value, request.Method, drawer,
            request.Lines.Select(l => (products[l.ProductId], l.Quantity)));
        db.Sales.Add(sale);
        foreach (var line in request.Lines.Where(l => products[l.ProductId].TrackStock))
        {
            await StockLedger.AddAsync(db, products[line.ProductId],
                StockMovement.Record(gymId, line.ProductId, request.LocationId, -line.Quantity, StockReason.Sale, tenant.GymUserId, saleId: sale.Id), now, cancellationToken);
        }

        if (request.Method == SaleMethod.CardOnFile)
        {
            // Charged last, once everything else is checked; Stripe's idempotency key is the sale, so a retry of this
            // request (Idempotency-Key replays the answer) can't charge twice.
            var charge = await billing.ChargeSavedCardAsync(
                request.GymUserId!.Value, sale.Total.Amount, sale.Total.Currency, string.Join(", ", sale.Lines.Select(l => $"{l.Quantity} × {l.ProductName}")),
                $"sale-{sale.Id}", cancellationToken);
            if (charge.Outcome != CardChargeOutcome.Charged)
            {
                return (charge.Outcome switch
                {
                    CardChargeOutcome.CardPaymentsUnavailable => SalesErrors.CardPaymentsUnavailable,
                    CardChargeOutcome.NoSavedCard => SalesErrors.NoSavedCard,
                    _ => SalesErrors.CardDeclined,
                }).ToProblem();
            }

            sale.PaidByCardOnFile(charge.ChargeRef!);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch
            {
                // The card was charged but the sale couldn't be saved: give the money back before failing.
                await billing.RefundSavedCardChargeAsync(charge.ChargeRef!, sale.Total.Amount, $"sale-undo-{sale.Id}", CancellationToken.None);
                throw;
            }

            return TypedResults.Created($"/api/v1/gyms/{gymId}/sales/{sale.Id}", ProductSaleResponse.From(sale));
        }

        await db.SaveChangesAsync(cancellationToken); // sale, lines and stock movements: one transaction
        return TypedResults.Created($"/api/v1/gyms/{gymId}/sales/{sale.Id}", ProductSaleResponse.From(sale));
    }

    private static async Task<Results<Ok<List<ProductSaleResponse>>, ProblemHttpResult>> ListAsync(
        Guid locationId, ITenantContext tenant, SalesDbContext db, ITenancyApi tenancy, CancellationToken cancellationToken)
    {
        if (!await LocationOkAsync(locationId, tenant, tenancy, cancellationToken))
        {
            return SalesErrors.LocationNotFound.ToProblem();
        }

        var rows = await db.Sales.AsNoTracking().Include(s => s.Lines).Where(s => s.LocationId == locationId).OrderByDescending(s => s.Id).Take(50).ToListAsync(cancellationToken);
        return TypedResults.Ok(rows.Select(ProductSaleResponse.From).ToList());
    }

    private static async Task<Ok<List<ProductSaleResponse>>> MineAsync(ITenantContext tenant, SalesDbContext db, CancellationToken cancellationToken)
    {
        var rows = await db.Sales.AsNoTracking().Include(s => s.Lines).Where(s => s.GymUserId == tenant.GymUserId).OrderByDescending(s => s.Id).Take(100).ToListAsync(cancellationToken);
        return TypedResults.Ok(rows.Select(ProductSaleResponse.From).ToList());
    }

    private static async Task<Results<Ok<ProductSaleResponse>, ProblemHttpResult>> RefundAsync(
        Guid id, ITenantContext tenant, SalesDbContext db, IAuditLog audit, IBillingApi billing, TimeProvider clock, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM sales.sales WHERE id = {id} FOR UPDATE", cancellationToken); // two refunds at once: one wins
        if (await db.Sales.Include(s => s.Lines).FirstOrDefaultAsync(s => s.Id == id, cancellationToken) is not { } sale || !tenant.CanActAt(sale.LocationId))
        {
            return SalesErrors.SaleNotFound.ToProblem();
        }

        if (sale.Status == SaleStatus.Refunded)
        {
            return SalesErrors.AlreadyRefunded.ToProblem();
        }

        Guid? drawer = null;
        if (sale.Method == SaleMethod.Cash)
        {
            if (await OpenDrawerAsync(db, sale.LocationId, cancellationToken) is not { } open)
            {
                return SalesErrors.DrawerClosed.ToProblem(); // the cash comes out of a drawer that's being counted
            }

            drawer = open.Id;
        }

        if (sale.CardChargeRef is { } chargeRef)
        {
            // Back to the card, under the row lock; the key is the sale, so a retry after a failed commit refunds once.
            await billing.RefundSavedCardChargeAsync(chargeRef, sale.Total.Amount, $"sale-refund-{sale.Id}", cancellationToken);
        }

        var now = clock.GetUtcNow();
        sale.Refund(drawer, now);
        var products = await db.Products.Where(p => sale.Lines.Select(l => l.ProductId).Contains(p.Id) && p.TrackStock).ToListAsync(cancellationToken);
        foreach (var product in products)
        {
            var quantity = sale.Lines.Single(l => l.ProductId == product.Id).Quantity;
            await StockLedger.AddAsync(db, product, StockMovement.Record(sale.GymId, product.Id, sale.LocationId, quantity, StockReason.Return, tenant.GymUserId, saleId: sale.Id), now, cancellationToken);
        }

        audit.Record(db, new AuditRecord(
            AuditActions.SaleRefunded, nameof(Sale), sale.Id,
            After: new { amount = sale.Total, method = sale.Method, items = sale.Lines.Select(l => $"{l.Quantity} × {l.ProductName}").ToList() },
            LocationId: sale.LocationId, SubjectGymUserId: sale.GymUserId));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Ok(ProductSaleResponse.From(sale));
    }

    private static async Task<Results<Ok<DrawerResponse>, NoContent>> CurrentAsync(Guid locationId, SalesDbContext db, CancellationToken cancellationToken) =>
        await OpenDrawerAsync(db, locationId, cancellationToken) is { } drawer
            ? TypedResults.Ok(await ResponseAsync(db, drawer, cancellationToken))
            : TypedResults.NoContent();

    private static async Task<Ok<List<DrawerResponse>>> ReportAsync(Guid? locationId, ITenantContext tenant, SalesDbContext db, CancellationToken cancellationToken)
    {
        var rows = (await db.Drawers.AsNoTracking().Where(d => d.ClosedAt != null && (locationId == null || d.LocationId == locationId))
                .OrderByDescending(d => d.ClosedAt).Take(60).ToListAsync(cancellationToken))
            .Where(d => tenant.CanActAt(d.LocationId)).ToList(); // Managers: their locations
        var result = new List<DrawerResponse>();
        foreach (var drawer in rows)
        {
            result.Add(await ResponseAsync(db, drawer, cancellationToken));
        }

        return TypedResults.Ok(result);
    }

    private static async Task<Results<Created<DrawerResponse>, ProblemHttpResult>> OpenAsync(
        OpenDrawerRequest request, ITenantContext tenant, SalesDbContext db, ITenancyApi tenancy, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (!await LocationOkAsync(request.LocationId, tenant, tenancy, cancellationToken))
        {
            return SalesErrors.LocationNotFound.ToProblem();
        }

        var currency = (await tenancy.GetGymByIdAsync(tenant.GymId!.Value, cancellationToken))?.Currency ?? "MKD";
        var drawer = CashDrawerSession.Open(tenant.GymId!.Value, request.LocationId, tenant.GymUserId!.Value, new Money(request.OpeningCash.Amount, currency), clock.GetUtcNow());
        db.Drawers.Add(drawer);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return SalesErrors.DrawerAlreadyOpen.ToProblem(); // one open drawer per location
        }

        return TypedResults.Created($"/api/v1/gyms/{tenant.GymId}/cash-drawers/current?locationId={request.LocationId}", await ResponseAsync(db, drawer, cancellationToken));
    }

    private static async Task<Results<Ok<DrawerResponse>, ProblemHttpResult>> CloseAsync(
        Guid id, CloseDrawerRequest request, ITenantContext tenant, SalesDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (await db.Drawers.FirstOrDefaultAsync(d => d.Id == id && d.ClosedAt == null, cancellationToken) is not { } drawer || !tenant.CanActAt(drawer.LocationId))
        {
            return SalesErrors.DrawerNotFound.ToProblem();
        }

        var (sales, refunds) = await CashAsync(db, drawer.Id, cancellationToken);
        var expected = new Money(drawer.OpeningCash.Amount + sales - refunds, drawer.OpeningCash.Currency);
        drawer.Close(tenant.GymUserId!.Value, expected, new Money(request.CountedCash.Amount, drawer.OpeningCash.Currency), request.Notes, clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await ResponseAsync(db, drawer, cancellationToken));
    }

    /// <summary>Cash taken in a drawer session, and cash given back from it (refunds may be of earlier sales).</summary>
    private static async Task<(long Sales, long Refunds)> CashAsync(SalesDbContext db, Guid drawerId, CancellationToken cancellationToken)
    {
        var sales = await db.Sales.Where(s => s.CashDrawerSessionId == drawerId && s.Method == SaleMethod.Cash).SumAsync(s => s.Total.Amount, cancellationToken);
        var refunds = await db.Sales.Where(s => s.RefundDrawerSessionId == drawerId && s.Method == SaleMethod.Cash && s.Status == SaleStatus.Refunded)
            .SumAsync(s => s.Total.Amount, cancellationToken);
        return (sales, refunds);
    }

    private static async Task<DrawerResponse> ResponseAsync(SalesDbContext db, CashDrawerSession d, CancellationToken cancellationToken)
    {
        var currency = d.OpeningCash.Currency;
        var (sales, refunds) = await CashAsync(db, d.Id, cancellationToken);
        var expected = d.IsOpen ? new Money(d.OpeningCash.Amount + sales - refunds, currency) : d.ExpectedCash;
        return new DrawerResponse(
            d.Id, d.LocationId, d.OpenedAt, d.OpeningCash, new Money(sales, currency), new Money(refunds, currency), expected, d.ClosedAt,
            d.IsOpen ? null : d.CountedCash, d.IsOpen ? null : d.Difference, d.Notes);
    }
}
