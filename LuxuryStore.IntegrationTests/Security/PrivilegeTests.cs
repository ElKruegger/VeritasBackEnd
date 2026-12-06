using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using LuxuryStore.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace LuxuryStore.IntegrationTests.Security;

/// <summary>
/// Becoming admin without being made one: by asking for it when signing up,
/// or by editing the access token (it sits in a cookie the attacker owns,
/// so they can change it at will). Only a token the API signed itself, with
/// its own key and algorithm, is believed.
/// </summary>
public class PrivilegeTests(VeritasApiFactory api)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Asking_for_the_admin_role_when_signing_up_creates_a_customer()
    {
        var visitor = api.NewVisitor();
        var email = $"wannabe-{Guid.NewGuid():N}@example.com";

        // Raw JSON: every spelling an attacker might try, which an anonymous
        // object can't hold ("role" and "Role" would collide).
        var body = $$"""
            {
              "firstName": "Wannabe", "lastName": "Admin",
              "email": "{{email}}", "password": "{{Visitor.Password}}",
              "role": "Admin", "Role": 1, "isAdmin": true
            }
            """;
        var response = await visitor.Http.PostAsync("/api/v1/auth/register",
            new StringContent(body, Encoding.UTF8, "application/json"), Ct);

        await response.ShouldHaveStatusAsync(HttpStatusCode.Created);
        (await visitor.MeAsync()).Role.ShouldBe("Customer");
        var stored = await api.QueryAsync((db, ct) => db.Users.SingleAsync(u => u.Email == email, ct));
        stored.Role.ShouldBe(UserRole.Customer);
    }

    [Fact]
    public async Task A_token_whose_role_was_edited_is_rejected()
    {
        var customer = await api.NewVisitor().SignUpAsync();
        var token = AccessToken(customer);

        // Same header and signature; only the payload says Admin now.
        var parts = token.Split('.');
        var payload = Encoding.UTF8.GetString(Base64UrlEncoder.DecodeBytes(parts[1]))
            .Replace("\"Customer\"", "\"Admin\"");
        var edited = $"{parts[0]}.{Base64UrlEncoder.Encode(payload)}.{parts[2]}";

        var response = await SendWithToken(edited, HttpMethod.Post, "/api/v1/brands");

        await response.ShouldHaveStatusAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task An_unsigned_token_is_rejected()
    {
        var customer = await api.NewVisitor().SignUpAsync();
        var payload = AccessToken(customer).Split('.')[1];

        // "alg": "none" and no signature: the classic JWT forgery.
        var header = Base64UrlEncoder.Encode("""{"alg":"none","typ":"JWT"}""");
        var unsigned = $"{header}.{payload}.";

        var response = await SendWithToken(unsigned, HttpMethod.Get, "/api/v1/auth/me");

        await response.ShouldHaveStatusAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_token_signed_with_another_key_is_rejected()
    {
        var customer = await api.NewVisitor().SignUpAsync();

        // Everything right (issuer, audience, lifetime, Admin role), except
        // the key: the attacker doesn't have the API's.
        var forged = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: "LuxuryStore.Api",
            audience: "LuxuryStore.Client",
            claims:
            [
                new Claim(JwtRegisteredClaimNames.Sub, customer.User!.Id.ToString()),
                new Claim(JwtRegisteredClaimNames.Email, customer.Email),
                new Claim("role", "Admin")
            ],
            expires: DateTime.UtcNow.AddMinutes(10),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes("an-attacker-key-that-is-long-enough-0123456789")),
                SecurityAlgorithms.HmacSha256)));

        var response = await SendWithToken(forged, HttpMethod.Post, "/api/v1/brands");

        await response.ShouldHaveStatusAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task The_untouched_token_is_accepted()
    {
        // The control for the tests above: sending a token by hand works,
        // so their 401s come from the edits.
        var customer = await api.NewVisitor().SignUpAsync();

        var response = await SendWithToken(AccessToken(customer), HttpMethod.Get, "/api/v1/auth/me");

        await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
    }

    private static string AccessToken(Visitor visitor) =>
        visitor.CookieValue("access_token")
        ?? throw new ShouldAssertException("The visitor has no access_token cookie.");

    private async Task<HttpResponseMessage> SendWithToken(string token, HttpMethod method, string path)
    {
        using var client = api.NewRawClient();
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add("Cookie", $"access_token={token}");
        if (method == HttpMethod.Post)
            request.Content = JsonContent.Create(new { name = "Forged Brand", slug = "forged-brand" });
        return await client.SendAsync(request, Ct);
    }
}
