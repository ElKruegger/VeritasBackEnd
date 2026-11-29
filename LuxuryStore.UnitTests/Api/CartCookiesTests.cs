using LuxuryStore_Backend.Controllers;
using Microsoft.AspNetCore.Http;

namespace LuxuryStore.UnitTests.Api;

public class CartCookiesTests
{
    private static string SetCookie(Action<HttpResponse> write)
    {
        var context = new DefaultHttpContext();
        write(context.Response);
        return context.Response.Headers.SetCookie.ToString().ToLowerInvariant();
    }

    [Fact]
    public void The_guest_bag_cookie_is_first_party_httponly_and_reaches_sign_in()
    {
        var cookie = SetCookie(r => CartCookies.Write(r, "token"));

        cookie.ShouldStartWith("cart_token=token;");
        cookie.ShouldContain("httponly");
        cookie.ShouldContain("secure");
        cookie.ShouldContain("samesite=lax");
        // /api/v1 covers both /api/v1/cart and /api/v1/auth (where bags merge).
        cookie.ShouldContain("path=/api/v1");
    }

    [Fact]
    public void Clearing_uses_the_same_attributes()
    {
        var cookie = SetCookie(CartCookies.Clear);

        cookie.ShouldStartWith("cart_token=;");
        cookie.ShouldContain("expires=thu, 01 jan 1970");
        cookie.ShouldContain("path=/api/v1");
        cookie.ShouldContain("samesite=lax");
    }
}
