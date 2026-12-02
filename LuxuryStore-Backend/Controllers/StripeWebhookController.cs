using LuxuryStore.Application.Interfaces;
using LuxuryStore_Backend.Middleware;
using Microsoft.AspNetCore.Mvc;

namespace LuxuryStore_Backend.Controllers;

/// <summary>
/// Where Stripe tells the API that a payment page was paid or expired.
///
/// Anyone on the internet can POST here, so nothing in the body is believed
/// until its Stripe-Signature header checks out against the webhook secret
/// (StripePaymentGateway.ParseWebhook): a forged "paid" gets a 400. Not a
/// browser endpoint: no cookies, no Origin check, not in the storefront's
/// API contract.
///
/// Answers 200 for every genuine event, including ones it ignores, so Stripe
/// stops resending them. Any other answer makes Stripe retry for days,
/// which is what recovers from a failure here.
/// </summary>
[ApiController]
[Route("api/v1/payments/stripe/webhook")]
[ApiExplorerSettings(IgnoreApi = true)]
[SkipOriginValidation]
public class StripeWebhookController(IPaymentGateway payments, ICheckoutService checkoutService) : ControllerBase
{
    // Stripe events are a few KB; anything bigger isn't one.
    private const long MaxPayloadBytes = 64 * 1024;

    [HttpPost]
    [RequestSizeLimit(MaxPayloadBytes)]
    public async Task<IActionResult> Receive(CancellationToken cancellationToken)
    {
        // The signature is computed over the exact bytes Stripe sent, so the
        // body is read raw, never model-bound and re-serialized.
        using var reader = new StreamReader(Request.Body);
        var payload = await reader.ReadToEndAsync(cancellationToken);

        var paymentEvent = payments.ParseWebhook(payload, Request.Headers["Stripe-Signature"].ToString());
        await checkoutService.HandlePaymentEventAsync(paymentEvent, cancellationToken);
        return Ok();
    }
}
