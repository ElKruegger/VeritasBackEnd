using LuxuryStore.Application.DTOs;
using Microsoft.EntityFrameworkCore;

namespace LuxuryStore.IntegrationTests.Security;

/// <summary>
/// Cross-site request forgery: a page on another site makes the victim's
/// browser send a request to the API, with the victim's cookies. The browser
/// always says where the request comes from (Origin, or Referer), and the
/// API only accepts state changes from the storefront.
/// </summary>
public class CsrfTests(VeritasApiFactory api)
{
    private const string EvilSite = "https://evil.example";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_change_sent_from_another_site_is_refused()
    {
        var victim = await api.NewVisitor().SignUpAsync();

        ReplaceOrigin(victim, EvilSite);

        var response = await victim.Http.PostAsJsonAsync("/api/v1/addresses", NewAddress, Visitor.Json, Ct);

        await response.ShouldHaveStatusAsync(HttpStatusCode.Forbidden);
        (await api.QueryAsync((db, ct) => db.Addresses.CountAsync(a => a.UserId == victim.User!.Id, ct))).ShouldBe(0);
    }

    [Fact]
    public async Task A_change_with_only_a_foreign_referer_is_refused()
    {
        // Some requests carry no Origin; the Referer still tells where they come from.
        var victim = await api.NewVisitor().SignUpAsync();
        victim.Http.DefaultRequestHeaders.Remove("Origin");
        victim.Http.DefaultRequestHeaders.Referrer = new Uri($"{EvilSite}/free-gift");

        var response = await victim.Http.PostAsJsonAsync("/api/v1/addresses", NewAddress, Visitor.Json, Ct);

        await response.ShouldHaveStatusAsync(HttpStatusCode.Forbidden);
        (await api.QueryAsync((db, ct) => db.Addresses.CountAsync(a => a.UserId == victim.User!.Id, ct))).ShouldBe(0);
    }

    [Fact]
    public async Task Signing_out_from_another_site_is_refused_too()
    {
        // Logout looks harmless, but forced logouts are CSRF too.
        var victim = await api.NewVisitor().SignUpAsync();
        ReplaceOrigin(victim, EvilSite);

        var response = await victim.Http.PostAsync("/api/v1/auth/logout", null, Ct);

        await response.ShouldHaveStatusAsync(HttpStatusCode.Forbidden);
        ReplaceOrigin(victim, VeritasApiFactory.StorefrontOrigin);
        await victim.MeAsync(); // still signed in
    }

    [Fact]
    public async Task The_same_change_from_the_storefront_goes_through()
    {
        // The control: it is the origin that was refused, not the request.
        var customer = await api.NewVisitor().SignUpAsync();

        var response = await customer.Http.PostAsJsonAsync("/api/v1/addresses", NewAddress, Visitor.Json, Ct);

        await response.ShouldHaveStatusAsync(HttpStatusCode.Created);
        var book = await customer.Http.GetFromJsonAsync<List<AddressDto>>("/api/v1/addresses", Visitor.Json, Ct);
        book!.Count.ShouldBe(1);
    }

    private static object NewAddress => new
    {
        recipientName = "Victim",
        line1 = "1 Attacker Way",
        city = "New York",
        state = "NY",
        postalCode = "10001",
        country = "US",
        isDefault = true
    };

    private static void ReplaceOrigin(Visitor visitor, string origin)
    {
        visitor.Http.DefaultRequestHeaders.Remove("Origin");
        visitor.Http.DefaultRequestHeaders.Add("Origin", origin);
    }
}
