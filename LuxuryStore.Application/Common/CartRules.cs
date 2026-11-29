using System.Security.Cryptography;
using LuxuryStore.Domain.Entities;

namespace LuxuryStore.Application.Common;

/// <summary>
/// The bag's quantity rules, as pure functions so they are tested on their
/// own (CartService only applies them).
/// </summary>
public static class CartRules
{
    /// <summary>The most of one piece (one size) a bag may hold.</summary>
    public const int MaxQuantityPerItem = 10;

    /// <summary>Guest bags untouched for this long are deleted.</summary>
    public static readonly TimeSpan GuestCartLifetime = TimeSpan.FromDays(30);

    /// <summary>Whether a variant can be put in a bag at all.</summary>
    public static bool IsBuyable(ProductVariant variant) =>
        variant.IsActive && variant.Product.IsActive && variant.StockQuantity > 0;

    /// <summary>The most a line of this variant may hold: its stock, capped per item.</summary>
    public static int Limit(ProductVariant variant) =>
        variant.IsActive && variant.Product.IsActive
            ? Math.Clamp(variant.StockQuantity, 0, MaxQuantityPerItem)
            : 0;

    /// <summary>Null when <paramref name="quantity"/> fits, otherwise why not.</summary>
    public static string? QuantityProblem(int quantity, ProductVariant variant)
    {
        var limit = Limit(variant);
        if (limit == 0) return "This size is sold out.";
        if (quantity <= limit) return null;
        return limit < MaxQuantityPerItem
            ? $"Only {limit} left in this size."
            : $"You can have up to {MaxQuantityPerItem} of each piece in your bag.";
    }

    /// <summary>
    /// A guest line meeting the same piece in the user's bag on sign-in: the
    /// quantities add up, within the limit. A line already above the limit
    /// (stock fell since it was added) is left as it is, never raised; the
    /// bag shows it as unavailable instead of changing it behind the
    /// customer's back.
    /// </summary>
    public static int MergedQuantity(int existing, int incoming, int limit) =>
        Math.Max(existing, Math.Min(existing + incoming, limit));

    /// <summary>
    /// A new random guest token (sent to the visitor in the cart cookie) and
    /// the hash stored in the database. Only the hash is stored, like refresh
    /// tokens: a copy of the database can't be used to open anyone's bag.
    /// </summary>
    public static (string Token, string Hash) NewGuestToken()
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return (token, HashGuestToken(token));
    }

    public static string HashGuestToken(string token) =>
        Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)));
}
