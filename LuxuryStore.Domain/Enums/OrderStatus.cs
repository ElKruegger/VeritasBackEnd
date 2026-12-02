namespace LuxuryStore.Domain.Enums;

/// <summary>
/// Where an order stands. Persisted as its string name, like UserRole.
///
/// PendingPayment → Paid when the payment provider confirms it (webhook),
/// PendingPayment → Cancelled when the payment page expires or the customer
/// starts another checkout. Only a PendingPayment order holds stock:
/// cancelling it gives the stock back. Later steps (Shipped, Delivered,
/// Refunded) come with order management.
/// </summary>
public enum OrderStatus
{
    PendingPayment = 0,
    Paid = 1,
    Cancelled = 2
}
