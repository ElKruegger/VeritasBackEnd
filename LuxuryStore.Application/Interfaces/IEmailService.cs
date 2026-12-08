using LuxuryStore.Domain.Entities;

namespace LuxuryStore.Application.Interfaces;

/// <summary>
/// The emails the store sends, by what they say rather than how they are
/// built or delivered: the wording, the links to the storefront and the
/// provider (Brevo) live in Infrastructure.
///
/// Never throws for a delivery problem: an email that can't be sent must not
/// fail the registration or the payment that triggered it. It is logged, and
/// the customer can ask for the confirmation link again.
/// </summary>
public interface IEmailService
{
    /// <summary>The link that confirms the address, carrying the raw token (only its hash is stored).</summary>
    Task SendEmailConfirmationAsync(User user, string token, CancellationToken cancellationToken = default);

    /// <summary>The receipt for an order that was just paid. Expects the order's Items to be loaded.</summary>
    Task SendOrderReceiptAsync(User user, Order order, CancellationToken cancellationToken = default);
}
