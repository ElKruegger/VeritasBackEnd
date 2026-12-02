using System.Security.Cryptography;

namespace LuxuryStore.Application.Common;

/// <summary>
/// The rules of checkout, as pure functions and constants so they are tested
/// on their own (CheckoutService and the mapping only apply them).
/// </summary>
public static class CheckoutRules
{
    /// <summary>Orders from this subtotal ship free (the promise in the storefront's banner).</summary>
    public const decimal FreeShippingThreshold = 500m;

    /// <summary>Flat shipping below the threshold.</summary>
    public const decimal StandardShippingCost = 25m;

    /// <summary>
    /// How long stock is held for an unpaid order. The payment page expires
    /// at the same moment; Stripe accepts 30 minutes to 24 hours, and the
    /// margin keeps the request above 30 minutes however slow it is.
    /// </summary>
    public static readonly TimeSpan ReservationLifetime = TimeSpan.FromMinutes(35);

    /// <summary>
    /// Extra wait before the cleanup job cancels an unpaid order whose hold
    /// ran out: normally the provider's "expired" notification does it, and
    /// this leaves it time to arrive first.
    /// </summary>
    public static readonly TimeSpan ExpiredOrderGracePeriod = TimeSpan.FromMinutes(15);

    /// <summary>The most addresses one account may keep.</summary>
    public const int MaxAddressesPerUser = 10;

    public static decimal ShippingCostFor(decimal subtotal) =>
        subtotal <= 0 || subtotal >= FreeShippingThreshold ? 0m : StandardShippingCost;

    /// <summary>An amount in USD as the payment provider wants it: whole cents.</summary>
    public static long ToCents(decimal amount) =>
        (long)decimal.Round(amount * 100m, 0, MidpointRounding.AwayFromZero);

    // Crockford's base32 without I, L, O, U: nothing to misread over the phone.
    private const string NumberAlphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>
    /// A new order reference, "VR-" and 8 random characters (32^8, about a
    /// trillion: a collision is practically impossible, and a unique index
    /// would reject one anyway). Random rather than sequential so a number
    /// doesn't reveal how many orders the shop takes.
    /// </summary>
    public static string NewOrderNumber() =>
        "VR-" + RandomNumberGenerator.GetString(NumberAlphabet, 8);

    /// <summary>
    /// Countries Véritas ships to (ISO 3166-1 alpha-2 code → English name).
    /// The storefront offers the same list.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> ShippingCountries = new Dictionary<string, string>
    {
        ["AT"] = "Austria",
        ["AU"] = "Australia",
        ["BE"] = "Belgium",
        ["BR"] = "Brazil",
        ["CA"] = "Canada",
        ["CH"] = "Switzerland",
        ["DE"] = "Germany",
        ["DK"] = "Denmark",
        ["ES"] = "Spain",
        ["FR"] = "France",
        ["GB"] = "United Kingdom",
        ["IE"] = "Ireland",
        ["IT"] = "Italy",
        ["JP"] = "Japan",
        ["NL"] = "Netherlands",
        ["NO"] = "Norway",
        ["PT"] = "Portugal",
        ["SE"] = "Sweden",
        ["US"] = "United States",
    };
}
