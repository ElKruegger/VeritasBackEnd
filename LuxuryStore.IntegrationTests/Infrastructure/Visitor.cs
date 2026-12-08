using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LuxuryStore.Application.DTOs;
using LuxuryStore_Backend.Contract;

namespace LuxuryStore.IntegrationTests.Infrastructure;

/// <summary>
/// One person using the storefront: a browser with its own cookies and IP.
/// Wraps the HTTP calls the tests repeat (create an account, add to the bag,
/// save an address, start a checkout), with the API's own JSON settings.
/// </summary>
public sealed class Visitor(HttpClient http, CookieContainer cookies, EmailOutbox emails)
{
    public static readonly JsonSerializerOptions Json = CreateJson();

    public HttpClient Http { get; } = http;

    /// <summary>A cookie the API set for this visitor, as the browser would hold it.</summary>
    public string? CookieValue(string name) =>
        cookies.GetAllCookies().FirstOrDefault(c => c.Name == name)?.Value;

    public UserDto? User { get; private set; }

    public string Email { get; private set; } = string.Empty;

    public const string Password = "Integration-Pass-123!";

    /// <summary>
    /// Creates an account and stays signed in (the API sets the auth
    /// cookies), then opens the confirmation link from the email like a
    /// customer would, unless told not to.
    /// </summary>
    public async Task<Visitor> SignUpAsync(bool confirmEmail = true)
    {
        Email = $"visitor-{Guid.NewGuid():N}@example.com";
        var response = await Http.PostAsJsonAsync("/api/v1/auth/register",
            new { firstName = "Test", lastName = "Visitor", email = Email, password = Password }, Json, TestContext.Current.CancellationToken);
        await response.ShouldHaveStatusAsync(HttpStatusCode.Created);
        if (confirmEmail) await ConfirmEmailAsync();
        User = await MeAsync();
        return this;
    }

    /// <summary>Opens the newest confirmation link the API emailed this visitor.</summary>
    public async Task ConfirmEmailAsync()
    {
        var response = await Http.PostAsJsonAsync("/api/v1/auth/confirm-email",
            new { token = emails.ConfirmationTokenFor(Email) }, Json, TestContext.Current.CancellationToken);
        await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
    }

    public async Task<UserDto> MeAsync()
    {
        var response = await Http.GetAsync("/api/v1/auth/me", TestContext.Current.CancellationToken);
        await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<UserDto>(Json, TestContext.Current.CancellationToken))!;
    }

    public async Task<CartDto> AddToBagAsync(Guid variantId, int quantity = 1)
    {
        var response = await Http.PostAsJsonAsync("/api/v1/cart/items",
            new { variantId, quantity }, Json, TestContext.Current.CancellationToken);
        await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<CartDto>(Json, TestContext.Current.CancellationToken))!;
    }

    public async Task<AddressDto> SaveAddressAsync(string recipient = "Test Visitor")
    {
        var response = await Http.PostAsJsonAsync("/api/v1/addresses", new
        {
            recipientName = recipient,
            line1 = "350 Fifth Avenue",
            city = "New York",
            state = "NY",
            postalCode = "10118",
            country = "US",
            isDefault = false
        }, Json, TestContext.Current.CancellationToken);
        await response.ShouldHaveStatusAsync(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<AddressDto>(Json, TestContext.Current.CancellationToken))!;
    }

    public async Task<CheckoutStartedDto> CheckoutAsync(Guid addressId)
    {
        var response = await Http.PostAsJsonAsync("/api/v1/checkout", new { addressId }, Json, TestContext.Current.CancellationToken);
        await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<CheckoutStartedDto>(Json, TestContext.Current.CancellationToken))!;
    }

    /// <summary>A placed order awaiting payment: a piece in the bag, an address, the checkout started.</summary>
    public async Task<CheckoutStartedDto> PlaceOrderAsync(Guid variantId, int quantity = 1)
    {
        await AddToBagAsync(variantId, quantity);
        var address = await SaveAddressAsync();
        return await CheckoutAsync(address.Id);
    }

    private static JsonSerializerOptions CreateJson()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        ApiJson.Configure(options);
        return options;
    }
}

public static class HttpResponseAssertions
{
    /// <summary>Like ShouldBe on the status code, but shows the response body when it fails.</summary>
    public static async Task ShouldHaveStatusAsync(this HttpResponseMessage response, HttpStatusCode expected)
    {
        if (response.StatusCode == expected) return;
        var body = await response.Content.ReadAsStringAsync();
        throw new ShouldAssertException(
            $"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri?.PathAndQuery} " +
            $"answered {(int)response.StatusCode} {response.StatusCode}, expected {(int)expected} {expected}. Body: {body}");
    }
}
