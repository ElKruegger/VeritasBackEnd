using System.Collections.Concurrent;
using LuxuryStore.Application.Interfaces;
using LuxuryStore.Infrastructure.Payments;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LuxuryStore.IntegrationTests.Infrastructure;

/// <summary>
/// Stripe without the network. Payment pages are made up (and every request
/// is recorded, so a test can check what would have been charged), but
/// webhooks go through the real StripePaymentGateway: the signature check
/// the tests attack is the production one.
/// </summary>
public sealed class FakePaymentGateway(
    IOptions<StripeOptions> options,
    ILogger<StripePaymentGateway> logger,
    PaymentRecorder recorder) : IPaymentGateway
{
    private readonly StripePaymentGateway _real = new(options, logger);

    public static string SessionIdFor(Guid orderId) => $"cs_test_{orderId:N}";

    public Task<PaymentSession> CreateSessionAsync(PaymentSessionRequest request, CancellationToken cancellationToken = default)
    {
        recorder.Requests[request.OrderId] = request;
        return Task.FromResult(new PaymentSession(
            SessionIdFor(request.OrderId),
            $"https://checkout.stripe.test/c/pay/{SessionIdFor(request.OrderId)}"));
    }

    public Task<bool> ExpireSessionAsync(string sessionId, CancellationToken cancellationToken = default) =>
        Task.FromResult(true);

    public PaymentEvent ParseWebhook(string payload, string signatureHeader) =>
        _real.ParseWebhook(payload, signatureHeader);
}

/// <summary>What the API asked the payment provider to charge, per order.</summary>
public sealed class PaymentRecorder
{
    public ConcurrentDictionary<Guid, PaymentSessionRequest> Requests { get; } = new();
}
