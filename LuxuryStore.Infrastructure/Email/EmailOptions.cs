namespace LuxuryStore.Infrastructure.Email;

/// <summary>
/// The "Email" configuration section. BrevoApiKey is a secret (user-secrets
/// locally, Email__BrevoApiKey on Render). Without it emails are not sent:
/// in Development they are written to the log instead, links included, so
/// the whole flow works locally with no account anywhere.
/// </summary>
public sealed class EmailOptions
{
    public const string SectionName = "Email";

    /// <summary>Brevo's transactional email API key ("xkeysib-...").</summary>
    public string BrevoApiKey { get; set; } = string.Empty;

    /// <summary>The sender, an address verified in Brevo.</summary>
    public string FromAddress { get; set; } = string.Empty;

    public string FromName { get; set; } = "Véritas";

    /// <summary>
    /// Where the links in the emails point (the storefront). Defaults to
    /// the first FRONTEND_URL, which production already sets.
    /// </summary>
    public string StorefrontUrl { get; set; } = string.Empty;
}
