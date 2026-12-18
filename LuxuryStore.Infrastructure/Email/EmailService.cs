using System.Globalization;
using System.Net;
using System.Text;
using LuxuryStore.Application.Interfaces;
using LuxuryStore.Domain.Entities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LuxuryStore.Infrastructure.Email;

/// <summary>
/// Writes the store's emails (HTML plus a plain-text twin, for clients that
/// show text only) and hands them to the transport. Every value that came
/// from a customer (names, address) is HTML-encoded: a first name like
/// &lt;script&gt; must arrive as text, not as markup.
///
/// The look follows the storefront: paper background, ink text, hairlines,
/// a serif for the display line, no images (they'd be blocked by default
/// in most mail clients anyway), no rounded corners.
/// </summary>
public sealed class EmailService(
    IEmailTransport transport,
    IOptions<EmailOptions> options,
    ILogger<EmailService> logger) : IEmailService
{
    private static readonly CultureInfo Usd = CultureInfo.GetCultureInfo("en-US");

    private string Storefront => options.Value.StorefrontUrl.TrimEnd('/');

    public Task SendEmailConfirmationAsync(User user, string token, CancellationToken cancellationToken = default)
    {
        var link = $"{Storefront}/account/confirm-email?token={Uri.EscapeDataString(token)}";

        var html = Layout(
            "Confirm your email",
            $"""
            <p style="margin:0 0 16px">Dear {Encode(user.FirstName)},</p>
            <p style="margin:0 0 24px">Welcome to Véritas. Confirm that this address is yours to place orders and receive their receipts.</p>
            {Button("Confirm email", link)}
            <p style="margin:24px 0 0;color:#6B6760;font-size:13px">The link works for 24 hours. If you didn't create an account, you can ignore this email.</p>
            """);
        var text =
            $"Dear {user.FirstName},\n\n" +
            "Welcome to Véritas. Confirm that this address is yours to place orders and receive their receipts:\n\n" +
            $"{link}\n\n" +
            "The link works for 24 hours. If you didn't create an account, you can ignore this email.";

        return SendAsync(user, "Confirm your email — Véritas", html, text, cancellationToken);
    }

    public Task SendOrderReceiptAsync(User user, Order order, CancellationToken cancellationToken = default)
    {
        var link = $"{Storefront}/account/orders/{order.Id}";
        var address = order.ShippingAddress;
        var addressLines = new[]
            {
                address.RecipientName, address.Line1, address.Line2,
                $"{address.City}, {address.State} {address.PostalCode}", address.Country
            }
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .ToList();

        var rows = new StringBuilder();
        foreach (var item in order.Items)
            rows.Append($"""
                <tr>
                  <td style="padding:12px 0;border-bottom:1px solid #E2DED6">
                    <div style="font-size:11px;letter-spacing:.12em;text-transform:uppercase;color:#6B6760">{Encode(item.BrandName)}</div>
                    <div>{Encode(item.ProductName)}</div>
                    <div style="font-size:13px;color:#6B6760">{Encode(item.Size)} · {item.Quantity} × {Price(item.UnitPrice)}</div>
                  </td>
                  <td style="padding:12px 0;border-bottom:1px solid #E2DED6;text-align:right;vertical-align:top">{Price(item.LineTotal)}</td>
                </tr>
                """);

        var html = Layout(
            "Thank you.",
            $"""
            <p style="margin:0 0 24px">Dear {Encode(user.FirstName)}, your order <strong>{Encode(order.Number)}</strong> is paid. We'll let you know when it ships.</p>
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="border-top:1px solid #E2DED6">
              {rows}
              <tr><td style="padding:12px 0 4px">Subtotal</td><td style="padding:12px 0 4px;text-align:right">{Price(order.Subtotal)}</td></tr>
              <tr><td style="padding:4px 0">Shipping</td><td style="padding:4px 0;text-align:right">{(order.ShippingCost == 0 ? "Complimentary" : Price(order.ShippingCost))}</td></tr>
              <tr><td style="padding:12px 0;border-top:1px solid #E2DED6"><strong>Total</strong></td><td style="padding:12px 0;border-top:1px solid #E2DED6;text-align:right"><strong>{Price(order.Total)}</strong></td></tr>
            </table>
            <p style="margin:24px 0 4px;font-size:11px;letter-spacing:.12em;text-transform:uppercase;color:#6B6760">Ships to</p>
            <p style="margin:0 0 24px">{string.Join("<br>", addressLines.Select(Encode))}</p>
            {Button("View your order", link)}
            """);

        var text = new StringBuilder()
            .Append($"Dear {user.FirstName}, your order {order.Number} is paid. We'll let you know when it ships.\n\n");
        foreach (var item in order.Items)
            text.Append($"{item.BrandName} {item.ProductName} ({item.Size}) — {item.Quantity} × {Price(item.UnitPrice)} = {Price(item.LineTotal)}\n");
        text.Append($"\nSubtotal: {Price(order.Subtotal)}\n")
            .Append($"Shipping: {(order.ShippingCost == 0 ? "Complimentary" : Price(order.ShippingCost))}\n")
            .Append($"Total: {Price(order.Total)}\n\n")
            .Append($"Ships to:\n{string.Join("\n", addressLines)}\n\n")
            .Append($"View your order: {link}");

        return SendAsync(user, $"Your order {order.Number} — Véritas", html, text.ToString(), cancellationToken);
    }

    private async Task SendAsync(User user, string subject, string html, string text, CancellationToken cancellationToken)
    {
        try
        {
            await transport.SendAsync(
                new EmailMessage(user.Email, $"{user.FirstName} {user.LastName}".Trim(), subject, html, text),
                cancellationToken);
        }
        // Not "ex is not OperationCanceledException": HttpClient reports its
        // own timeout as a TaskCanceledException, and a slow provider is a
        // delivery problem like any other. Only a cancelled request (the
        // caller gave up) is let through.
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // See IEmailService: delivery problems never fail the request.
            logger.LogError(ex, "Could not send \"{Subject}\" to user {UserId}", subject, user.Id);
        }
    }

    private static string Encode(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

    /// <summary>Like the storefront's formatPrice: "$4,800", or "$49.50" when there are cents.</summary>
    private static string Price(decimal amount) =>
        "$" + amount.ToString(amount % 1 == 0 ? "N0" : "N2", Usd);

    private static string Button(string label, string url) =>
        $"""<a href="{Encode(url)}" style="display:inline-block;padding:14px 28px;background:#111111;color:#F5F3EE;text-decoration:none;font-size:12px;letter-spacing:.14em;text-transform:uppercase">{Encode(label)}</a>""";

    private static string Layout(string heading, string body) => $"""
        <!DOCTYPE html>
        <html lang="en">
        <body style="margin:0;padding:0;background:#F5F3EE">
          <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background:#F5F3EE">
            <tr><td align="center" style="padding:40px 16px">
              <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="max-width:560px;color:#111111;font-family:Helvetica,Arial,sans-serif;font-size:15px;line-height:1.6">
                <tr><td style="padding-bottom:32px;border-bottom:1px solid #E2DED6;font-family:Georgia,'Times New Roman',serif;font-size:22px;letter-spacing:.2em;text-transform:uppercase">Véritas</td></tr>
                <tr><td style="padding:32px 0 8px;font-family:Georgia,'Times New Roman',serif;font-size:34px;line-height:1.2">{Encode(heading)}</td></tr>
                <tr><td style="padding:16px 0 32px">{body}</td></tr>
                <tr><td style="padding-top:24px;border-top:1px solid #E2DED6;font-size:12px;color:#6B6760">Véritas — a portfolio project. No real orders are fulfilled and no real payments are taken.</td></tr>
              </table>
            </td></tr>
          </table>
        </body>
        </html>
        """;
}
