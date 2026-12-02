using LuxuryStore.Domain.Enums;

namespace LuxuryStore.Application.DTOs;

// Validation rules for these DTOs live in Validation/OrderValidators.cs.

/// <summary>Body of POST /api/v1/checkout.</summary>
public class StartCheckoutDto
{
    /// <summary>One of the customer's saved addresses.</summary>
    public Guid AddressId { get; set; }
}

/// <summary>The order that was created, and where to pay for it.</summary>
public class CheckoutStartedDto
{
    public Guid OrderId { get; set; }
    public string OrderNumber { get; set; } = string.Empty;

    /// <summary>The payment page (Stripe Checkout) to send the customer to.</summary>
    public string PaymentUrl { get; set; } = string.Empty;
}

/// <summary>A line of the order history.</summary>
public class OrderSummaryDto
{
    public Guid Id { get; set; }
    public string Number { get; set; } = string.Empty;
    public OrderStatus Status { get; set; }
    public DateTime CreatedAt { get; set; }
    public decimal Total { get; set; }

    /// <summary>Number of pieces (the sum of the quantities).</summary>
    public int ItemCount { get; set; }

    /// <summary>The first piece's image, for the list.</summary>
    public string? ImageUrl { get; set; }
    public string? ImageAltText { get; set; }
}

public class OrderDto
{
    public Guid Id { get; set; }
    public string Number { get; set; } = string.Empty;
    public OrderStatus Status { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? PaidAt { get; set; }
    public DateTime? CancelledAt { get; set; }

    public decimal Subtotal { get; set; }
    public decimal ShippingCost { get; set; }
    public decimal Total { get; set; }

    public ShippingAddressDto ShippingAddress { get; set; } = new();
    public IReadOnlyList<OrderItemDto> Items { get; set; } = [];
}

public class ShippingAddressDto
{
    public string RecipientName { get; set; } = string.Empty;
    public string Line1 { get; set; } = string.Empty;
    public string? Line2 { get; set; }
    public string City { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public string PostalCode { get; set; } = string.Empty;
    public string Country { get; set; } = string.Empty;
    public string? Phone { get; set; }
}

public class OrderItemDto
{
    public Guid Id { get; set; }
    public string ProductSlug { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public string BrandName { get; set; } = string.Empty;
    public string Size { get; set; } = string.Empty;
    public string? ImageUrl { get; set; }
    public string? ImageAltText { get; set; }
    public decimal UnitPrice { get; set; }
    public int Quantity { get; set; }
    public decimal LineTotal { get; set; }
}

/// <summary>Query string of GET /api/v1/orders.</summary>
public class OrderQueryParams
{
    public int PageNumber { get; set; } = 1;
    public int PageSize { get; set; } = 10;
}
