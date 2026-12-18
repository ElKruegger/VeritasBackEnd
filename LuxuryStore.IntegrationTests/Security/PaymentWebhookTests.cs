using System.Security.Cryptography;
using System.Text;
using LuxuryStore.Application.Common;
using LuxuryStore.Domain.Entities;
using LuxuryStore.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace LuxuryStore.IntegrationTests.Security;

/// <summary>
/// A fake "it's paid": the webhook URL is public, so anyone can post a
/// made-up Stripe event to it. Only an event signed with the webhook secret,
/// recently, for this order's payment page and for its exact amount, marks
/// an order as paid.
/// </summary>
public class PaymentWebhookTests(VeritasApiFactory api)
{
    private const string Webhook = "/api/v1/payments/stripe/webhook";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_unsigned_payment_is_refused()
    {
        var order = await PlacedOrderAsync();

        var response = await PostAsync(PaidEvent(order), signature: null);

        await response.ShouldHaveStatusAsync(HttpStatusCode.BadRequest);
        (await StatusOf(order)).ShouldBe(OrderStatus.PendingPayment);
    }

    [Fact]
    public async Task A_payment_signed_with_another_secret_is_refused()
    {
        var order = await PlacedOrderAsync();
        var payload = PaidEvent(order);

        var response = await PostAsync(payload, Sign(payload, secret: "whsec_attacker"));

        await response.ShouldHaveStatusAsync(HttpStatusCode.BadRequest);
        (await StatusOf(order)).ShouldBe(OrderStatus.PendingPayment);
    }

    [Fact]
    public async Task A_genuine_event_edited_after_signing_is_refused()
    {
        var order = await PlacedOrderAsync();
        var genuine = PaidEvent(order, paymentStatus: "unpaid");
        var signature = Sign(genuine);

        var response = await PostAsync(genuine.Replace("\"unpaid\"", "\"paid\""), signature);

        await response.ShouldHaveStatusAsync(HttpStatusCode.BadRequest);
        (await StatusOf(order)).ShouldBe(OrderStatus.PendingPayment);
    }

    [Fact]
    public async Task An_old_event_replayed_later_is_refused()
    {
        var order = await PlacedOrderAsync();
        var payload = PaidEvent(order);

        var response = await PostAsync(payload, Sign(payload, at: DateTimeOffset.UtcNow.AddMinutes(-10)));

        await response.ShouldHaveStatusAsync(HttpStatusCode.BadRequest);
        (await StatusOf(order)).ShouldBe(OrderStatus.PendingPayment);
    }

    [Fact]
    public async Task A_signed_payment_of_the_wrong_amount_does_not_pay_the_order()
    {
        var order = await PlacedOrderAsync();
        var payload = PaidEvent(order, amountCents: 100);

        var response = await PostAsync(payload, Sign(payload));

        // Acknowledged (Stripe would retry forever otherwise), but left unpaid for a person to look at.
        await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
        (await StatusOf(order)).ShouldBe(OrderStatus.PendingPayment);
    }

    [Fact]
    public async Task A_signed_payment_from_another_payment_page_does_not_pay_the_order()
    {
        var order = await PlacedOrderAsync();
        var payload = PaidEvent(order, sessionId: "cs_test_someone_elses_page");

        var response = await PostAsync(payload, Sign(payload));

        await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
        (await StatusOf(order)).ShouldBe(OrderStatus.PendingPayment);
    }

    [Fact]
    public async Task A_genuine_payment_pays_the_order()
    {
        // The control: the refusals above are about what was wrong in them.
        var order = await PlacedOrderAsync();
        var payload = PaidEvent(order);

        var response = await PostAsync(payload, Sign(payload));

        await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
        (await StatusOf(order)).ShouldBe(OrderStatus.Paid);
    }

    [Fact]
    public async Task A_paid_order_gets_exactly_one_receipt_even_if_Stripe_repeats_the_event()
    {
        var (order, customer) = await PlacedOrderWithCustomerAsync();
        var payload = PaidEvent(order);

        (await PostAsync(payload, Sign(payload))).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await PostAsync(payload, Sign(payload))).StatusCode.ShouldBe(HttpStatusCode.OK); // Stripe retries

        var receipt = api.Emails.To(customer.Email).Where(m => m.Subject.Contains(order.Number)).ShouldHaveSingleItem();
        receipt.Text.ShouldContain($"/account/orders/{order.Id}");
    }

    [Fact]
    public async Task A_refused_payment_sends_no_receipt()
    {
        var (order, customer) = await PlacedOrderWithCustomerAsync();
        var payload = PaidEvent(order, amountCents: 100);

        await PostAsync(payload, Sign(payload));

        api.Emails.To(customer.Email).ShouldNotContain(m => m.Subject.Contains(order.Number));
    }

    private async Task<Order> PlacedOrderAsync() => (await PlacedOrderWithCustomerAsync()).Order;

    private async Task<(Order Order, Visitor Customer)> PlacedOrderWithCustomerAsync()
    {
        var customer = await api.NewVisitor().SignUpAsync();
        var started = await customer.PlaceOrderAsync((await api.PieceAsync()).VariantId);
        var order = await api.QueryAsync((db, ct) => db.Orders.AsNoTracking().SingleAsync(o => o.Id == started.OrderId, ct));
        return (order, customer);
    }

    private Task<OrderStatus> StatusOf(Order order) =>
        api.QueryAsync((db, ct) => db.Orders.Where(o => o.Id == order.Id).Select(o => o.Status).SingleAsync(ct));

    /// <summary>A checkout.session.completed event as Stripe sends it.</summary>
    private static string PaidEvent(Order order, long? amountCents = null, string? sessionId = null, string paymentStatus = "paid") => $$"""
        {
          "id": "evt_{{Guid.NewGuid():N}}",
          "object": "event",
          "type": "checkout.session.completed",
          "created": {{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}},
          "data": {
            "object": {
              "id": "{{sessionId ?? FakePaymentGateway.SessionIdFor(order.Id)}}",
              "object": "checkout.session",
              "client_reference_id": "{{order.Id}}",
              "amount_total": {{amountCents ?? CheckoutRules.ToCents(order.Total)}},
              "payment_status": "{{paymentStatus}}",
              "payment_intent": "pi_{{Guid.NewGuid():N}}",
              "status": "complete"
            }
          }
        }
        """;

    /// <summary>The Stripe-Signature header: HMAC-SHA256 of "timestamp.body" with the webhook secret.</summary>
    private static string Sign(string payload, string secret = VeritasApiFactory.WebhookSecret, DateTimeOffset? at = null)
    {
        var timestamp = (at ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{timestamp}.{payload}"));
        return $"t={timestamp},v1={Convert.ToHexStringLower(hash)}";
    }

    private async Task<HttpResponseMessage> PostAsync(string payload, string? signature)
    {
        // Stripe's servers: no cookies, no Origin.
        using var client = api.NewRawClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, Webhook)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        if (signature is not null) request.Headers.TryAddWithoutValidation("Stripe-Signature", signature);
        return await client.SendAsync(request, Ct);
    }
}
