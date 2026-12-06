using System.Text;
using LuxuryStore.Application.Common;
using LuxuryStore.Application.DTOs;
using Microsoft.EntityFrameworkCore;

namespace LuxuryStore.IntegrationTests.Security;

/// <summary>
/// Changing the price: the request body is the attacker's, so anything it
/// says about money is ignored. The bag, the order and what the payment page
/// charges all come from the catalog's prices in the database.
/// </summary>
public class PricingTests(VeritasApiFactory api)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_price_sent_with_a_piece_is_ignored()
    {
        var piece = await api.PieceAsync();
        var visitor = api.NewVisitor();

        var response = await visitor.Http.PostAsJsonAsync("/api/v1/cart/items", new
        {
            variantId = piece.VariantId,
            quantity = 1,
            unitPrice = 0.01m,
            price = 0.01m,
            lineTotal = 0.01m,
            total = 0.01m
        }, Visitor.Json, Ct);

        await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
        var bag = (await response.Content.ReadFromJsonAsync<CartDto>(Visitor.Json, Ct))!;
        bag.Items.Single().UnitPrice.ShouldBe(piece.Price);
        bag.Subtotal.ShouldBe(piece.Price);
    }

    [Fact]
    public async Task Checkout_charges_the_catalog_price_whatever_the_request_says()
    {
        var piece = await api.PieceAsync(skip: 1);
        var customer = await api.NewVisitor().SignUpAsync();
        await customer.AddToBagAsync(piece.VariantId, quantity: 2);
        var address = await customer.SaveAddressAsync();

        var response = await customer.Http.PostAsJsonAsync("/api/v1/checkout", new
        {
            addressId = address.Id,
            total = 1m,
            subtotal = 1m,
            shippingCost = 0m,
            items = new[] { new { variantId = piece.VariantId, quantity = 2, unitPrice = 0.5m } }
        }, Visitor.Json, Ct);

        await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
        var started = (await response.Content.ReadFromJsonAsync<CheckoutStartedDto>(Visitor.Json, Ct))!;

        var subtotal = piece.Price * 2;
        var order = await api.QueryAsync((db, ct) => db.Orders.SingleAsync(o => o.Id == started.OrderId, ct));
        order.Subtotal.ShouldBe(subtotal);
        order.Total.ShouldBe(subtotal + CheckoutRules.ShippingCostFor(subtotal));

        // And the payment page asks for exactly that.
        var charged = api.Payments.Requests[started.OrderId];
        charged.Lines.Single().UnitPrice.ShouldBe(piece.Price);
        charged.Lines.Single().Quantity.ShouldBe(2);
        charged.ShippingCost.ShouldBe(order.ShippingCost);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("11")] // over CartRules.MaxQuantityPerItem
    [InlineData("999999")]
    [InlineData("2147483648")] // int.MaxValue + 1: must not wrap to a negative
    [InlineData("1.5")]
    [InlineData("\"1\"")]
    [InlineData("null")]
    public async Task A_quantity_that_makes_no_sense_is_refused(string quantity)
    {
        var piece = await api.PieceAsync();
        var visitor = api.NewVisitor();
        var body = $$"""{"variantId":"{{piece.VariantId}}","quantity":{{quantity}}}""";

        var response = await visitor.Http.PostAsync("/api/v1/cart/items",
            new StringContent(body, Encoding.UTF8, "application/json"), Ct);

        await response.ShouldHaveStatusAsync(HttpStatusCode.BadRequest);
        var bag = await visitor.Http.GetFromJsonAsync<CartDto>("/api/v1/cart", Visitor.Json, Ct);
        bag!.Items.ShouldBeEmpty();
    }
}
