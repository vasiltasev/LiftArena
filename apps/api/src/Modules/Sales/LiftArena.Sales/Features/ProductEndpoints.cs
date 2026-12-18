using FluentValidation;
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

namespace LiftArena.Sales.Features;

internal sealed record CategoryRequest(string Name, bool IsActive = true);

internal sealed record CategoryResponse(Guid Id, string Name, bool IsActive);

internal sealed record ProductRequest(Guid? CategoryId, string Name, Money Price, bool TrackStock, int? LowStockThreshold, bool IsActive = true);

internal sealed record ProductResponse(Guid Id, Guid? CategoryId, string Name, Money Price, bool TrackStock, int? LowStockThreshold, bool IsActive)
{
    public static ProductResponse From(Product p) => new(p.Id, p.CategoryId, p.Name, p.Price, p.TrackStock, p.LowStockThreshold, p.IsActive);
}

/// <param name="Delta">Positive for a delivery, negative for damaged items; any sign for a correction.</param>
internal sealed record StockMovementRequest(Guid ProductId, Guid LocationId, int Delta, StockReason Reason, string? Note);

internal sealed record StockRow(Guid ProductId, string Name, int Quantity, int? LowStockThreshold, bool Low);

internal sealed class CategoryValidator : AbstractValidator<CategoryRequest>
{
    public CategoryValidator() =>
        RuleFor(r => r.Name).Must(n => !string.IsNullOrWhiteSpace(n)).WithErrorCode("common.required").MaximumLength(100).WithErrorCode("common.too_long");
}

internal sealed class ProductValidator : AbstractValidator<ProductRequest>
{
    public ProductValidator()
    {
        RuleFor(r => r.Name).Must(n => !string.IsNullOrWhiteSpace(n)).WithErrorCode("common.required").MaximumLength(120).WithErrorCode("common.too_long");
        RuleFor(r => r.Price.Amount).GreaterThanOrEqualTo(0).WithErrorCode("sales.price_invalid");
        RuleFor(r => r.LowStockThreshold).InclusiveBetween(0, 10_000).WithErrorCode("sales.threshold_invalid");
    }
}

internal sealed class StockMovementValidator : AbstractValidator<StockMovementRequest>
{
    public StockMovementValidator()
    {
        RuleFor(r => r.Delta).NotEqual(0).InclusiveBetween(-10_000, 10_000).WithErrorCode("sales.quantity_invalid");
        RuleFor(r => r).Must(r => r.Reason switch
        {
            StockReason.Delivery => r.Delta > 0,
            StockReason.Damaged => r.Delta < 0,
            StockReason.Correction => true,
            _ => false, // sales and returns come from sales (#51)
        }).WithErrorCode("sales.quantity_invalid").OverridePropertyName("delta");
        RuleFor(r => r.Note).MaximumLength(300).WithErrorCode("common.too_long");
    }
}

/// <summary>
/// Products and stock (#50). Owners and Managers keep the product list; everyone at the desk sees it and the stock of
/// their locations and records deliveries; damaged items and corrections are for Owners and Managers. Price changes
/// are audited.
/// </summary>
internal static class ProductEndpoints
{
    public static void Map(RouteGroupBuilder gym)
    {
        gym.MapGet("/product-categories", async (SalesDbContext db, CancellationToken ct) =>
                TypedResults.Ok((await db.Categories.AsNoTracking().OrderBy(c => c.Name).ToListAsync(ct)).Select(c => new CategoryResponse(c.Id, c.Name, c.IsActive)).ToList()))
            .WithName("GetProductCategories").WithTags("Sales").WithSummary("Product categories").RequirePermission(Permissions.SalesUse);
        gym.MapPost("/product-categories", CreateCategoryAsync).WithName("CreateProductCategory").WithTags("Sales").WithSummary("Add a category")
            .WithValidation<CategoryRequest>().RequirePermission(Permissions.ProductsManage);
        gym.MapPut("/product-categories/{id:guid}", UpdateCategoryAsync).WithName("UpdateProductCategory").WithTags("Sales").WithSummary("Rename or hide a category")
            .WithValidation<CategoryRequest>().RequirePermission(Permissions.ProductsManage).ProducesProblem(StatusCodes.Status404NotFound);
        gym.MapGet("/products", ListAsync).WithName("GetProducts").WithTags("Sales").WithSummary("Products (active, or all with includeArchived)")
            .RequirePermission(Permissions.SalesUse);
        gym.MapPost("/products", CreateAsync).WithName("CreateProduct").WithTags("Sales").WithSummary("Add a product")
            .WithValidation<ProductRequest>().RequirePermission(Permissions.ProductsManage).ProducesProblem(StatusCodes.Status404NotFound);
        gym.MapPut("/products/{id:guid}", UpdateAsync).WithName("UpdateProduct").WithTags("Sales").WithSummary("Change a product (price changes are audited)")
            .WithValidation<ProductRequest>().RequirePermission(Permissions.ProductsManage).ProducesProblem(StatusCodes.Status404NotFound);
        gym.MapGet("/stock", StockAsync).WithName("GetStock").WithTags("Sales").WithSummary("Stock of counted products at a location")
            .RequirePermission(Permissions.SalesUse).ProducesProblem(StatusCodes.Status404NotFound);
        gym.MapPost("/stock-movements", MoveAsync).WithName("RecordStockMovement").WithTags("Sales")
            .WithSummary("Record a delivery (desk), damaged items or a correction (Owner, Manager)").WithValidation<StockMovementRequest>()
            .RequirePermission(Permissions.SalesUse).ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<Created<CategoryResponse>> CreateCategoryAsync(CategoryRequest request, ITenantContext tenant, SalesDbContext db, CancellationToken cancellationToken)
    {
        var category = ProductCategory.Create(tenant.GymId!.Value, request.Name);
        db.Categories.Add(category);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created($"/api/v1/gyms/{tenant.GymId}/product-categories/{category.Id}", new CategoryResponse(category.Id, category.Name, category.IsActive));
    }

    private static async Task<Results<Ok<CategoryResponse>, ProblemHttpResult>> UpdateCategoryAsync(Guid id, CategoryRequest request, SalesDbContext db, CancellationToken cancellationToken)
    {
        if (await db.Categories.FirstOrDefaultAsync(c => c.Id == id, cancellationToken) is not { } category)
        {
            return SalesErrors.CategoryNotFound.ToProblem();
        }

        category.Change(request.Name, request.IsActive);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(new CategoryResponse(category.Id, category.Name, category.IsActive));
    }

    private static async Task<Ok<List<ProductResponse>>> ListAsync(SalesDbContext db, CancellationToken cancellationToken, bool includeArchived = false) =>
        TypedResults.Ok((await db.Products.AsNoTracking().Where(p => includeArchived || p.IsActive).OrderBy(p => p.Name).ToListAsync(cancellationToken))
            .Select(ProductResponse.From).ToList());

    private static async Task<Results<Created<ProductResponse>, ProblemHttpResult>> CreateAsync(
        ProductRequest request, ITenantContext tenant, SalesDbContext db, ITenancyApi tenancy, CancellationToken cancellationToken)
    {
        if (await DetailsAsync(request, tenant, db, tenancy, cancellationToken) is not { } details)
        {
            return SalesErrors.CategoryNotFound.ToProblem();
        }

        var product = Product.Create(tenant.GymId!.Value, details);
        db.Products.Add(product);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created($"/api/v1/gyms/{tenant.GymId}/products/{product.Id}", ProductResponse.From(product));
    }

    private static async Task<Results<Ok<ProductResponse>, ProblemHttpResult>> UpdateAsync(
        Guid id, ProductRequest request, ITenantContext tenant, SalesDbContext db, ITenancyApi tenancy, IAuditLog audit, CancellationToken cancellationToken)
    {
        if (await db.Products.FirstOrDefaultAsync(p => p.Id == id, cancellationToken) is not { } product)
        {
            return SalesErrors.ProductNotFound.ToProblem();
        }

        if (await DetailsAsync(request, tenant, db, tenancy, cancellationToken) is not { } details)
        {
            return SalesErrors.CategoryNotFound.ToProblem();
        }

        var before = new { name = product.Name, price = product.Price, active = product.IsActive };
        product.Change(details);
        audit.Record(db, new AuditRecord(AuditActions.ProductChanged, nameof(Product), product.Id, Before: before, After: new { name = product.Name, price = product.Price, active = product.IsActive }));
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(ProductResponse.From(product));
    }

    /// <summary>The gym's currency on the price, and a category of this gym (or none).</summary>
    private static async Task<ProductDetails?> DetailsAsync(ProductRequest request, ITenantContext tenant, SalesDbContext db, ITenancyApi tenancy, CancellationToken cancellationToken)
    {
        if (request.CategoryId is { } category && !await db.Categories.AnyAsync(c => c.Id == category, cancellationToken))
        {
            return null;
        }

        var currency = (await tenancy.GetGymByIdAsync(tenant.GymId!.Value, cancellationToken))?.Currency ?? "MKD";
        return new ProductDetails(request.CategoryId, request.Name, new Money(request.Price.Amount, currency), request.TrackStock, request.LowStockThreshold, request.IsActive);
    }

    private static async Task<Results<Ok<List<StockRow>>, ProblemHttpResult>> StockAsync(
        Guid locationId, ITenantContext tenant, SalesDbContext db, ITenancyApi tenancy, CancellationToken cancellationToken)
    {
        if (!tenant.CanActAt(locationId) || !(await tenancy.GetActiveLocationIdsAsync(tenant.GymId!.Value, cancellationToken)).Contains(locationId))
        {
            return SalesErrors.LocationNotFound.ToProblem();
        }

        var quantities = await db.StockMovements.AsNoTracking().Where(m => m.LocationId == locationId)
            .GroupBy(m => m.ProductId).Select(g => new { g.Key, Quantity = g.Sum(m => m.Delta) }).ToDictionaryAsync(x => x.Key, x => x.Quantity, cancellationToken);
        var products = await db.Products.AsNoTracking().Where(p => p.TrackStock && p.IsActive).OrderBy(p => p.Name).ToListAsync(cancellationToken);
        return TypedResults.Ok(products.Select(p =>
        {
            var quantity = quantities.GetValueOrDefault(p.Id);
            return new StockRow(p.Id, p.Name, quantity, p.LowStockThreshold, p.LowStockThreshold is { } t && quantity <= t);
        }).ToList());
    }

    private static async Task<Results<Created<StockRow>, ProblemHttpResult>> MoveAsync(
        StockMovementRequest request, ITenantContext tenant, SalesDbContext db, ITenancyApi tenancy, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (request.Reason != StockReason.Delivery && !tenant.HasPermission(Permissions.ProductsManage))
        {
            return SalesErrors.MovementNotAllowed.ToProblem();
        }

        if (!tenant.CanActAt(request.LocationId) || !(await tenancy.GetActiveLocationIdsAsync(tenant.GymId!.Value, cancellationToken)).Contains(request.LocationId))
        {
            return SalesErrors.LocationNotFound.ToProblem();
        }

        if (await db.Products.FirstOrDefaultAsync(p => p.Id == request.ProductId, cancellationToken) is not { } product)
        {
            return SalesErrors.ProductNotFound.ToProblem();
        }

        if (!product.TrackStock)
        {
            return SalesErrors.NotTracked.ToProblem();
        }

        var movement = StockMovement.Record(tenant.GymId!.Value, product.Id, request.LocationId, request.Delta, request.Reason, tenant.GymUserId, request.Note);
        await StockLedger.AddAsync(db, product, movement, clock.GetUtcNow(), cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        var quantity = await StockLedger.QuantityAsync(db, product.Id, request.LocationId, cancellationToken);
        return TypedResults.Created(
            $"/api/v1/gyms/{tenant.GymId}/stock?locationId={request.LocationId}",
            new StockRow(product.Id, product.Name, quantity, product.LowStockThreshold, product.LowStockThreshold is { } t && quantity <= t));
    }
}
