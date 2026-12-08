using System.Net.Http.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LuxuryStore.Infrastructure.Email;

/// <summary>A finished email, ready to hand to a provider.</summary>
public sealed record EmailMessage(string ToAddress, string ToName, string Subject, string Html, string Text);

/// <summary>How an email leaves the API. Swapped for a recording fake in the integration tests.</summary>
public interface IEmailTransport
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default);
}

/// <summary>
/// Brevo's transactional API over HTTPS. Not SMTP on purpose: Render's free
/// instances block outbound SMTP ports (25, 465, 587), while 443 is open.
/// </summary>
public sealed class BrevoEmailTransport(HttpClient http, IOptions<EmailOptions> options) : IEmailTransport
{
    public const string Endpoint = "https://api.brevo.com/v3/smtp/email";

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        var settings = options.Value;
        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
        {
            Content = JsonContent.Create(new
            {
                sender = new { name = settings.FromName, email = settings.FromAddress },
                to = new[] { new { email = message.ToAddress, name = message.ToName } },
                subject = message.Subject,
                htmlContent = message.Html,
                textContent = message.Text
            })
        };
        request.Headers.Add("api-key", settings.BrevoApiKey);

        using var response = await http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            // Brevo's error body explains the refusal (unverified sender,
            // bad key) and never contains the key itself.
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new HttpRequestException($"Brevo answered {(int)response.StatusCode}: {body}");
        }
    }
}

/// <summary>
/// Used when no Brevo key is configured. In Development the email is
/// written to the log, link included, so a developer can click through the
/// flow. Anywhere else only a warning is logged: a confirmation link in a
/// production log would let whoever reads the logs confirm someone's address.
/// </summary>
public sealed class LogEmailTransport(IHostEnvironment environment, ILogger<LogEmailTransport> logger) : IEmailTransport
{
    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        if (environment.IsDevelopment())
            logger.LogInformation("Email not sent (no Email:BrevoApiKey), to {To}: {Subject}\n{Text}",
                message.ToAddress, message.Subject, message.Text);
        else
            logger.LogWarning("Email \"{Subject}\" not sent: Email:BrevoApiKey is not configured", message.Subject);
        return Task.CompletedTask;
    }
}
