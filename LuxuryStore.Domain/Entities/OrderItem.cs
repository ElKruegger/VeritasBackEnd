using LuxuryStore.Domain.Common;

namespace LuxuryStore.Domain.Entities;

/// <summary>
/// A line of an order: what was bought, as it was when it was bought. The
/// variant reference is kept only to give stock back if the order is
/// cancelled, and becomes null if the variant is later deleted; the copied
/// fields are what the order shows.
/// </summary>
public class OrderItem : BaseEntity
{
    public Guid OrderId { get; set; }
    public Order Order { get; set; } = null!;

    public Guid? ProductVariantId { get; set; }
    public ProductVariant? ProductVariant { get; set; }

    public string ProductSlug { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public string BrandName { get; set; } = string.Empty;
    public string Size { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;

    /// <summary>The image as stored in the catalog (a storage path), resolved to a URL when read.</summary>
    public string? ImagePath { get; set; }
    public string? ImageAltText { get; set; }

    public decimal UnitPrice { get; set; }
    public int Quantity { get; set; }
    public decimal LineTotal { get; set; }
}
