using LuxuryStore.Domain.Entities;
using LuxuryStore.Infrastructure.Email;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using static LuxuryStore.UnitTests.TestHelpers;

namespace LuxuryStore.UnitTests.Infrastructure;

/// <summary>
/// What the emails say and where their links go, with the transport faked.
/// Customer-typed values must reach the HTML as text: a first name is input
/// like any other.
/// </summary>
public class EmailServiceTests
{
    private readonly IEmailTransport _transport = Substitute.For<IEmailTransport>();
    private readonly List<EmailMessage> _sent = [];
    private readonly EmailService _sut;

    public EmailServiceTests()
    {
        _transport.SendAsync(Arg.Do<EmailMessage>(_sent.Add), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        _sut = new EmailService(_transport,
            Options.Create(new EmailOptions { StorefrontUrl = "https://shop.example/" }),
            NullLogger<EmailService>.Instance);
    }

    private static User Customer(string firstName = "Erick") =>
        new() { Email = "erick@example.com", FirstName = firstName, LastName = "Krug" };

    [Fact]
    public async Task The_confirmation_email_links_to_the_storefront_with_the_token()
    {
        await _sut.SendEmailConfirmationAsync(Customer(), "abc_DEF-123", Ct);

        var email = _sent.ShouldHaveSingleItem();
        email.ToAddress.ShouldBe("erick@example.com");
        email.Text.ShouldContain("https://shop.example/account/confirm-email?token=abc_DEF-123");
        email.Html.ShouldContain("href=\"https://shop.example/account/confirm-email?token=abc_DEF-123\"");
    }

    [Fact]
    public async Task A_name_with_markup_arrives_as_text()
    {
        await _sut.SendEmailConfirmationAsync(Customer("<script>alert(1)</script>"), "token", Ct);

        var html = _sent.ShouldHaveSingleItem().Html;
        html.ShouldNotContain("<script>");
        html.ShouldContain("&lt;script&gt;alert(1)&lt;/script&gt;");
    }

    [Fact]
    public async Task The_receipt_lists_the_pieces_the_totals_and_the_order_link()
    {
        var order = new Order
        {
            Number = "VR-TEST0001", Subtotal = 4800m, ShippingCost = 0m, Total = 4800m,
            ShippingAddress = new ShippingAddress { RecipientName = "Erick Krug", Line1 = "350 Fifth Avenue", City = "New York", State = "NY", PostalCode = "10118", Country = "US" }
        };
        order.Items.Add(new OrderItem { BrandName = "Zegna", ProductName = "Oasi Cashmere Overcoat", Size = "EU 48", Quantity = 1, UnitPrice = 4800m, LineTotal = 4800m });

        await _sut.SendOrderReceiptAsync(Customer(), order, Ct);

        var email = _sent.ShouldHaveSingleItem();
        email.Subject.ShouldContain("VR-TEST0001");
        email.Html.ShouldContain("Oasi Cashmere Overcoat");
        email.Html.ShouldContain("$4,800");
        email.Html.ShouldContain("Complimentary");
        email.Text.ShouldContain($"https://shop.example/account/orders/{order.Id}");
    }

    [Fact]
    public async Task A_provider_failure_does_not_reach_the_caller()
    {
        _transport.SendAsync(Arg.Any<EmailMessage>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new HttpRequestException("Brevo answered 401")));

        await Should.NotThrowAsync(() => _sut.SendEmailConfirmationAsync(Customer(), "token", Ct));
    }
}
