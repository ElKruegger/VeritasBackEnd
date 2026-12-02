using System.Security.Cryptography;
using System.Text;
using LuxuryStore.Application.Exceptions;
using LuxuryStore.Application.Interfaces;
using LuxuryStore.Infrastructure.Payments;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace LuxuryStore.UnitTests.Infrastructure;

/// <summary>
/// The webhook side of the Stripe gateway, offline: requests are signed here
/// the way Stripe signs them (HMAC-SHA256 of "timestamp.body" with the
/// webhook secret), so the real verification code runs against them.
/// </summary>
public class StripePaymentGatewayTests
{
    private const string Secret = "whsec_test_secret";

    private static StripePaymentGateway Gateway(string webhookSecret = Secret) =>
        new(Options.Create(new StripeOptions { SecretKey = "sk_test_x", WebhookSecret = webhookSecret, StorefrontUrl = "http://localhost:3000" }),
            NullLogger<StripePaymentGateway>.Instance);

    private static string Sign(string payload, string secret = Secret, DateTimeOffset? at = null)
    {
        var timestamp = (at ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{timestamp}.{payload}"));
        return $"t={timestamp},v1={Convert.ToHexStringLower(hash)}";
    }

    private static string SessionEvent(string type, Guid orderId, string paymentStatus = "paid") => $$"""
        {
          "id": "evt_test_1",
          "object": "event",
          "type": "{{type}}",
          "created": 1795000000,
          "data": {
            "object": {
              "id": "cs_test_1",
              "object": "checkout.session",
              "client_reference_id": "{{orderId}}",
              "amount_total": 52000,
              "payment_status": "{{paymentStatus}}",
              "payment_intent": "pi_test_1",
              "status": "complete"
            }
          }
        }
        """;

    [Fact]
    public void A_signed_completed_session_is_a_payment_for_its_order()
    {
        var orderId = Guid.NewGuid();
        var payload = SessionEvent("checkout.session.completed", orderId);

        var paymentEvent = Gateway().ParseWebhook(payload, Sign(payload));

        paymentEvent.Kind.ShouldBe(PaymentEventKind.Paid);
        paymentEvent.OrderId.ShouldBe(orderId);
        paymentEvent.SessionId.ShouldBe("cs_test_1");
        paymentEvent.AmountTotalCents.ShouldBe(52000);
        paymentEvent.PaymentReference.ShouldBe("pi_test_1");
    }

    [Fact]
    public void A_completed_session_not_yet_paid_is_not_a_payment()
    {
        var payload = SessionEvent("checkout.session.completed", Guid.NewGuid(), paymentStatus: "unpaid");

        Gateway().ParseWebhook(payload, Sign(payload)).Kind.ShouldBe(PaymentEventKind.Other);
    }

    [Fact]
    public void An_expired_session_is_abandoned()
    {
        var payload = SessionEvent("checkout.session.expired", Guid.NewGuid(), paymentStatus: "unpaid");

        Gateway().ParseWebhook(payload, Sign(payload)).Kind.ShouldBe(PaymentEventKind.Abandoned);
    }

    [Fact]
    public void A_forged_signature_is_rejected()
    {
        var payload = SessionEvent("checkout.session.completed", Guid.NewGuid());

        Should.Throw<InvalidWebhookException>(() => Gateway().ParseWebhook(payload, Sign(payload, secret: "whsec_attacker")));
    }

    [Fact]
    public void A_body_changed_after_signing_is_rejected()
    {
        var payload = SessionEvent("checkout.session.completed", Guid.NewGuid());
        var signature = Sign(payload);

        Should.Throw<InvalidWebhookException>(() =>
            Gateway().ParseWebhook(payload.Replace("52000", "1"), signature));
    }

    [Fact]
    public void A_replayed_old_request_is_rejected()
    {
        var payload = SessionEvent("checkout.session.completed", Guid.NewGuid());

        Should.Throw<InvalidWebhookException>(() =>
            Gateway().ParseWebhook(payload, Sign(payload, at: DateTimeOffset.UtcNow.AddHours(-1))));
    }

    [Fact]
    public void A_request_without_a_signature_is_rejected()
    {
        var payload = SessionEvent("checkout.session.completed", Guid.NewGuid());

        Should.Throw<InvalidWebhookException>(() => Gateway().ParseWebhook(payload, string.Empty));
    }

    [Fact]
    public void Without_a_webhook_secret_webhooks_are_unavailable_not_accepted()
    {
        var payload = SessionEvent("checkout.session.completed", Guid.NewGuid());

        Should.Throw<PaymentUnavailableException>(() => Gateway(webhookSecret: "").ParseWebhook(payload, Sign(payload)));
    }
}
