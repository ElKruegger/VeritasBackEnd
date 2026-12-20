using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using LuxuryStore.Infrastructure.Email;

namespace LuxuryStore.IntegrationTests.Infrastructure;

/// <summary>
/// Stands in for Brevo: every email the API sends lands here instead of an
/// inbox, so the tests can read it, open its links, and count receipts.
/// </summary>
public sealed partial class EmailOutbox : IEmailTransport
{
    private readonly ConcurrentQueue<EmailMessage> _sent = new();

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        _sent.Enqueue(message);
        return Task.CompletedTask;
    }

    /// <summary>Everything sent to this address, oldest first.</summary>
    public IReadOnlyList<EmailMessage> To(string address) =>
        _sent.Where(m => string.Equals(m.ToAddress, address, StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>The token of the newest confirmation link sent to this address.</summary>
    public string ConfirmationTokenFor(string address)
    {
        var email = To(address).LastOrDefault(m => m.Subject.StartsWith("Confirm your email"))
            ?? throw new ShouldAssertException($"No confirmation email was sent to {address}.");
        return ConfirmationLink().Match(email.Text) is { Success: true } match
            ? Uri.UnescapeDataString(match.Groups[1].Value)
            : throw new ShouldAssertException("The confirmation email has no link.");
    }

    [GeneratedRegex(@"/account/confirm-email\?token=([^\s""&]+)")]
    private static partial Regex ConfirmationLink();
}
