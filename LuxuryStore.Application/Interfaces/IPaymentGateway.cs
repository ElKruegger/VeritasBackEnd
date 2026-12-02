namespace LuxuryStore.Application.Interfaces;

/// <summary>
/// The payment provider, as checkout sees it. The Application layer only
/// knows this interface; Infrastructure implements it with Stripe Checkout
/// (Payments/StripePaymentGateway). That keeps Stripe's SDK out of the
/// business rules and lets CheckoutService be tested with a fake.
///
/// The card is typed on the provider's own page, never on Véritas: the API
/// only ever sees amounts and references.
/// </summary>
public interface IPaymentGateway
{
    /// <summary>
    /// Creates the hosted payment page for an order. Safe to retry for the
    /// same order: the provider answers a repeated request with the same page.
    /// Throws PaymentUnavailableException when the provider can't be used.
    /// </summary>
    Task<PaymentSession> CreateSessionAsync(PaymentSessionRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Closes a payment page so it can no longer be paid. True when it is
    /// closed (now or before); false when it was already paid.
    /// </summary>
    Task<bool> ExpireSessionAsync(string sessionId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads a webhook notification after checking that the provider signed
    /// it. Throws InvalidWebhookException when the signature doesn't match.
    /// </summary>
    PaymentEvent ParseWebhook(string payload, string signatureHeader);
}

public sealed record PaymentSessionRequest(
    Guid OrderId,
    string OrderNumber,
    string CustomerEmail,
    IReadOnlyList<PaymentLine> Lines,
    decimal ShippingCost,
    DateTime ExpiresAt);

public sealed record PaymentLine(string Name, string Description, decimal UnitPrice, int Quantity, string? ImageUrl);

public sealed record PaymentSession(string Id, string Url);

public enum PaymentEventKind
{
    /// <summary>The customer paid.</summary>
    Paid,

    /// <summary>The page expired or the payment failed: nothing will be paid.</summary>
    Abandoned,

    /// <summary>Anything checkout doesn't act on (acknowledged and ignored).</summary>
    Other
}

/// <summary>A verified notification from the payment provider.</summary>
public sealed record PaymentEvent(
    PaymentEventKind Kind,
    string EventId,
    string? SessionId = null,
    Guid? OrderId = null,
    long? AmountTotalCents = null,
    string? PaymentReference = null);
