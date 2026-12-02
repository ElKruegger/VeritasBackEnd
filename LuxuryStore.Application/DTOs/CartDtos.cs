namespace LuxuryStore.Application.DTOs;

// Validation rules for these DTOs live in Validation/CartValidators.cs.

public class AddCartItemDto
{
    public Guid VariantId { get; set; }
    public int Quantity { get; set; } = 1;
}

public class UpdateCartItemDto
{
    public int Quantity { get; set; }
}

/// <summary>
/// The bag as the storefront shows it. Prices are today's prices, computed
/// by the API on every read: the client never sends or totals prices.
/// </summary>
public class CartDto
{
    public IReadOnlyList<CartItemDto> Items { get; set; } = [];

    /// <summary>Number of pieces (the sum of the quantities), for the header.</summary>
    public int ItemCount { get; set; }

    public decimal Subtotal { get; set; }

    /// <summary>What shipping this bag would cost (free from CheckoutRules.FreeShippingThreshold).</summary>
    public decimal ShippingCost { get; set; }

    /// <summary>Subtotal plus shipping: what checkout would charge today.</summary>
    public decimal Total { get; set; }

    /// <summary>True when a line can't be bought as it is (sold out, fewer left, withdrawn).</summary>
    public bool HasUnavailableItems { get; set; }
}

public class CartItemDto
{
    public Guid Id { get; set; }
    public Guid VariantId { get; set; }
    public Guid ProductId { get; set; }
    public string ProductSlug { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public string BrandName { get; set; } = string.Empty;

    /// <summary>The variant's label, e.g. "UK 9" or "One size".</summary>
    public string Size { get; set; } = string.Empty;

    public string? ImageUrl { get; set; }
    public string? ImageAltText { get; set; }

    public decimal UnitPrice { get; set; }
    public int Quantity { get; set; }
    public decimal LineTotal { get; set; }

    /// <summary>The most this line can hold right now (stock, capped per item); 0 when it can't be bought.</summary>
    public int MaxQuantity { get; set; }

    /// <summary>False when the piece was withdrawn or fewer are left than the quantity in the bag.</summary>
    public bool IsAvailable { get; set; }
}
