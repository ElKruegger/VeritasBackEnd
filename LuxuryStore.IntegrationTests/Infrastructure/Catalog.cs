using LuxuryStore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LuxuryStore.IntegrationTests.Infrastructure;

/// <summary>A piece from the seeded catalog, with the price the database says it costs.</summary>
public sealed record CatalogPiece(Guid VariantId, Guid ProductId, decimal Price);

public static class Catalog
{
    /// <summary>An active, in-stock piece; skip picks a different one.</summary>
    public static Task<CatalogPiece> PieceAsync(this VeritasApiFactory api, int skip = 0) =>
        api.WithDbAsync(db => db.ProductVariants
            .Where(v => v.IsActive && v.Product.IsActive && v.StockQuantity > 0)
            .OrderBy(v => v.Sku)
            .Skip(skip)
            .Select(v => new CatalogPiece(v.Id, v.ProductId, v.PriceOverride ?? v.Product.BasePrice))
            .FirstAsync(TestContext.Current.CancellationToken));

    public static Task<T> QueryAsync<T>(this VeritasApiFactory api, Func<AppDbContext, CancellationToken, Task<T>> query) =>
        api.WithDbAsync(db => query(db, TestContext.Current.CancellationToken));
}
