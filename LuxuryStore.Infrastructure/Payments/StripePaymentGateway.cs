using LuxuryStore.Application.Common;
using LuxuryStore.Application.Exceptions;
using LuxuryStore.Application.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Stripe;
using Stripe.Checkout;

namespace LuxuryStore.Infrastructure.Payments;

/// <summary>
/// IPaymentGateway with Stripe Checkout: Stripe hosts the payment page, so
/// card details never reach Véritas (no PCI scope beyond the simplest
/// self-assessment). Cards only: other methods confirm later and would need
/// more states than this checkout has.
/// </summary>
public sealed class StripePaymentGateway(IOptions<StripeOptions> options, ILogger<StripePaymentGateway> logger) : IPaymentGateway
{
    private const string Currency = "usd";

    private readonly StripeOptions _options = options.Value;
    private StripeClient? _client;

    private StripeClient Client
    {
        get
        {
            if (string.IsNullOrWhiteSpace(_options.SecretKey) || string.IsNullOrWhiteSpace(_options.StorefrontUrl))
                throw new PaymentUnavailableException("Checkout isn't available right now.");
            return _client ??= new StripeClient(_options.SecretKey);
        }
    }

    public async Task<PaymentSession> CreateSessionAsync(PaymentSessionRequest request, CancellationToken cancellationToken = default)
    {
        var storefront = _options.StorefrontUrl.TrimEnd('/');
        var metadata = new Dictionary<string, string>
        {
            ["order_id"] = request.OrderId.ToString(),
            ["order_number"] = request.OrderNumber
        };

        var createOptions = new SessionCreateOptions
        {
            Mode = "payment",
            // How the webhook finds the order again.
            ClientReferenceId = request.OrderId.ToString(),
            Metadata = metadata,
            CustomerEmail = request.CustomerEmail,
            AllowedPaymentMethodTypes = ["card"],
            ExpiresAt = request.ExpiresAt,
            SuccessUrl = $"{storefront}/checkout/success?order={request.OrderId}",
            CancelUrl = $"{storefront}/bag",
            LineItems = request.Lines.Select(line => new SessionLineItemOptions
            {
                Quantity = line.Quantity,
                PriceData = new SessionLineItemPriceDataOptions
                {
                    Currency = Currency,
                    UnitAmount = CheckoutRules.ToCents(line.UnitPrice),
                    ProductData = new SessionLineItemPriceDataProductDataOptions
                    {
                        Name = line.Name,
                        Description = line.Description,
                        // Stripe fetches the image itself: only public https URLs.
                        Images = line.ImageUrl is { } url && url.StartsWith("https://", StringComparison.Ordinal)
                            ? [url]
                            : null
                    }
                }
            }).ToList(),
            ShippingOptions =
            [
                new SessionShippingOptionOptions
                {
                    ShippingRateData = new SessionShippingOptionShippingRateDataOptions
                    {
                        Type = "fixed_amount",
                        DisplayName = request.ShippingCost == 0 ? "Complimentary shipping" : "Standard shipping",
                        FixedAmount = new SessionShippingOptionShippingRateDataFixedAmountOptions
                        {
                            Amount = CheckoutRules.ToCents(request.ShippingCost),
                            Currency = Currency
                        }
                    }
                }
            ],
            PaymentIntentData = new SessionPaymentIntentDataOptions
            {
                Description = $"Véritas order {request.OrderNumber}",
                Metadata = metadata
            }
        };

        // Idempotency key: if this request is retried (a timeout after
        // Stripe already created the page), Stripe answers with the same
        // page instead of opening a second one for the same order.
        var requestOptions = new RequestOptions { IdempotencyKey = $"checkout-session-{request.OrderId}" };

        try
        {
            var session = await new SessionService(Client).CreateAsync(createOptions, requestOptions, cancellationToken);
            return new PaymentSession(session.Id, session.Url);
        }
        catch (StripeException ex)
        {
            logger.LogError(ex, "Stripe refused the payment page for order {OrderNumber}", request.OrderNumber);
            throw new PaymentUnavailableException("Payment is unavailable right now. Please try again in a few minutes.", ex);
        }
    }

    public async Task<bool> ExpireSessionAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        var sessions = new SessionService(Client);
        try
        {
            await sessions.ExpireAsync(sessionId, cancellationToken: cancellationToken);
            return true;
        }
        catch (StripeException)
        {
            // Stripe refuses to expire a page that isn't open any more: find
            // out whether it was paid or had already expired.
            var session = await sessions.GetAsync(sessionId, cancellationToken: cancellationToken);
            return session.Status != "complete";
        }
    }

    public PaymentEvent ParseWebhook(string payload, string signatureHeader)
    {
        if (string.IsNullOrWhiteSpace(_options.WebhookSecret))
            throw new PaymentUnavailableException("Webhooks aren't configured.");

        Event stripeEvent;
        try
        {
            // Checks the Stripe-Signature header (an HMAC of the body with
            // the webhook secret, plus a timestamp that must be under 5
            // minutes old, so a captured request can't be replayed later).
            // throwOnApiVersionMismatch: false, because the endpoint's API
            // version is chosen in the Stripe dashboard and only the few
            // stable fields read below are needed.
            stripeEvent = EventUtility.ConstructEvent(
                payload, signatureHeader, _options.WebhookSecret, throwOnApiVersionMismatch: false);
        }
        catch (StripeException ex)
        {
            throw new InvalidWebhookException("Invalid webhook signature.", ex);
        }

        if (stripeEvent.Data.Object is not Session session)
            return new PaymentEvent(PaymentEventKind.Other, stripeEvent.Id);

        var kind = stripeEvent.Type switch
        {
            // "completed" also fires for methods that confirm later; only a
            // page already marked "paid" means the money is there.
            EventTypes.CheckoutSessionCompleted when session.PaymentStatus == "paid" => PaymentEventKind.Paid,
            EventTypes.CheckoutSessionAsyncPaymentSucceeded => PaymentEventKind.Paid,
            EventTypes.CheckoutSessionExpired => PaymentEventKind.Abandoned,
            EventTypes.CheckoutSessionAsyncPaymentFailed => PaymentEventKind.Abandoned,
            _ => PaymentEventKind.Other
        };

        return new PaymentEvent(
            kind,
            stripeEvent.Id,
            session.Id,
            Guid.TryParse(session.ClientReferenceId, out var orderId) ? orderId : null,
            session.AmountTotal,
            session.PaymentIntentId);
    }
}
