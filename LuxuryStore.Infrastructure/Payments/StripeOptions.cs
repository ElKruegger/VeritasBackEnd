namespace LuxuryStore.Infrastructure.Payments;

/// <summary>
/// The "Stripe" configuration section. Both keys are secrets: user-secrets
/// locally, environment variables (Stripe__SecretKey, Stripe__WebhookSecret)
/// on Render. Without them the API still starts; only checkout answers 503.
/// </summary>
public sealed class StripeOptions
{
    public const string SectionName = "Stripe";

    /// <summary>The API key, "sk_test_..." (test mode) — never a live key in this project.</summary>
    public string SecretKey { get; set; } = string.Empty;

    /// <summary>
    /// The webhook signing secret, "whsec_...": from the webhook endpoint in
    /// the Stripe dashboard, or printed by `stripe listen` locally.
    /// </summary>
    public string WebhookSecret { get; set; } = string.Empty;

    /// <summary>
    /// Where Stripe sends the customer back (the storefront). Defaults to
    /// the first FRONTEND_URL, which production already sets.
    /// </summary>
    public string StorefrontUrl { get; set; } = string.Empty;
}
