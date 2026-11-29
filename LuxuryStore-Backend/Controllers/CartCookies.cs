using LuxuryStore.Application.Common;

namespace LuxuryStore_Backend.Controllers;

/// <summary>
/// The guest bag cookie: the random token that finds a visitor's bag (only
/// its hash is stored). Written and cleared only here, with one set of
/// options, for the same reason as AuthCookies: a deletion is ignored by the
/// browser unless its attributes match the original's.
/// </summary>
internal static class CartCookies
{
    public const string GuestToken = "cart_token";

    // Wider than the bag endpoints on purpose: sign-in (/api/v1/auth/...)
    // must receive it to move the guest bag into the account.
    private const string Path = "/api/v1";

    /// <summary>Sets (or renews) the cookie: it lives as long as an idle guest bag does.</summary>
    public static void Write(HttpResponse response, string token) =>
        response.Cookies.Append(GuestToken, token, Options(DateTimeOffset.UtcNow.Add(CartRules.GuestCartLifetime)));

    public static void Clear(HttpResponse response) =>
        response.Cookies.Delete(GuestToken, Options(expires: null));

    public static string? Read(HttpRequest request) =>
        request.Cookies.TryGetValue(GuestToken, out var token) && !string.IsNullOrEmpty(token) ? token : null;

    // Same attributes as the auth cookies (see AuthCookies for why Lax).
    private static CookieOptions Options(DateTimeOffset? expires) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Lax,
        Path = Path,
        Expires = expires,
        IsEssential = true
    };
}
