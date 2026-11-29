using LuxuryStore.Domain.Common;

namespace LuxuryStore.Domain.Entities;

/// <summary>One line of a bag: a variant (a size of a product) and how many.</summary>
public class CartItem : BaseEntity
{
    public Guid CartId { get; set; }
    public Cart Cart { get; set; } = null!;

    public Guid ProductVariantId { get; set; }
    public ProductVariant ProductVariant { get; set; } = null!;

    public int Quantity { get; set; }
}
