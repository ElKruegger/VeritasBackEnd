using LuxuryStore.Domain.Common;
using LuxuryStore.Domain.Enums;

namespace LuxuryStore.Domain.Entities;

/// <summary>
/// A purchase. Everything the order needs later is copied into it when it is
/// placed (the lines' names, sizes and prices, the shipping address), so
/// renaming a product, changing a price or deleting an address never changes
/// an order that was already placed.
///
/// Prices in USD, like the catalog (brief section 11).
/// </summary>
public class Order : BaseEntity
{
    /// <summary>The reference customers see and quote ("VR-7K2M9QXD").</summary>
    public string Number { get; set; } = string.Empty;

    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    public OrderStatus Status { get; set; } = OrderStatus.PendingPayment;

    public decimal Subtotal { get; set; }
    public decimal ShippingCost { get; set; }
    public decimal Total { get; set; }

    public ShippingAddress ShippingAddress { get; set; } = new();

    /// <summary>The payment provider's checkout session (Stripe Checkout), once created.</summary>
    public string? PaymentSessionId { get; set; }

    /// <summary>The provider's payment reference, once paid (for refunds and support).</summary>
    public string? PaymentReference { get; set; }

    /// <summary>
    /// Until when the stock is held for this order while it waits for
    /// payment. The payment page expires at the same moment.
    /// </summary>
    public DateTime ReservedUntil { get; set; }

    public DateTime? PaidAt { get; set; }
    public DateTime? CancelledAt { get; set; }

    public ICollection<OrderItem> Items { get; set; } = new List<OrderItem>();
}

/// <summary>
/// The address an order ships to, copied from the customer's address book
/// when the order is placed. Stored in the order's own row (an EF Core
/// complex type), not as a reference to the Address, which may be edited
/// or deleted afterwards.
/// </summary>
public class ShippingAddress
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
