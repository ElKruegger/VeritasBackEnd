using LuxuryStore.Application.Common;
using LuxuryStore.Application.DTOs;
using Microsoft.EntityFrameworkCore;

namespace LuxuryStore.IntegrationTests.Security;

/// <summary>
/// Changing an id in the URL (IDOR): a signed-in customer must never reach
/// another customer's orders, addresses or bag. The answer is 404, the same
/// as for an id that doesn't exist, so it doesn't even confirm the id is
/// real; and nothing of the owner's changes.
/// </summary>
public class OwnershipTests(VeritasApiFactory api)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_customer_cannot_read_another_customers_order()
    {
        var owner = await api.NewVisitor().SignUpAsync();
        var order = await owner.PlaceOrderAsync((await api.PieceAsync()).VariantId);
        var intruder = await api.NewVisitor().SignUpAsync();

        var response = await intruder.Http.GetAsync($"/api/v1/orders/{order.OrderId}", Ct);

        await response.ShouldHaveStatusAsync(HttpStatusCode.NotFound);
        var history = await intruder.Http.GetFromJsonAsync<PagedResult<OrderSummaryDto>>("/api/v1/orders", Visitor.Json, Ct);
        history!.Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_order_of_another_customer_looks_exactly_like_one_that_does_not_exist()
    {
        var owner = await api.NewVisitor().SignUpAsync();
        var order = await owner.PlaceOrderAsync((await api.PieceAsync()).VariantId);
        var intruder = await api.NewVisitor().SignUpAsync();

        var someoneElses = await intruder.Http.GetAsync($"/api/v1/orders/{order.OrderId}", Ct);
        var nobodys = await intruder.Http.GetAsync($"/api/v1/orders/{Guid.NewGuid()}", Ct);

        someoneElses.StatusCode.ShouldBe(nobodys.StatusCode);
        (await someoneElses.Content.ReadAsStringAsync(Ct)).Replace(order.OrderId.ToString(), "ID")
            .ShouldBe((await nobodys.Content.ReadAsStringAsync(Ct)).Replace(nobodys.RequestMessage!.RequestUri!.Segments[^1], "ID"));
    }

    [Fact]
    public async Task A_customer_cannot_edit_or_delete_another_customers_address()
    {
        var owner = await api.NewVisitor().SignUpAsync();
        var address = await owner.SaveAddressAsync(recipient: "The Owner");
        var intruder = await api.NewVisitor().SignUpAsync();

        var edit = await intruder.Http.PutAsJsonAsync($"/api/v1/addresses/{address.Id}", new
        {
            recipientName = "The Intruder",
            line1 = "1 Elsewhere Street",
            city = "Nowhere",
            state = "NA",
            postalCode = "00000",
            country = "US",
            isDefault = true
        }, Visitor.Json, Ct);
        var delete = await intruder.Http.DeleteAsync($"/api/v1/addresses/{address.Id}", Ct);

        await edit.ShouldHaveStatusAsync(HttpStatusCode.NotFound);
        await delete.ShouldHaveStatusAsync(HttpStatusCode.NotFound);
        var stored = await api.QueryAsync((db, ct) => db.Addresses.SingleAsync(a => a.Id == address.Id, ct));
        stored.RecipientName.ShouldBe("The Owner");
        stored.UserId.ShouldBe(owner.User!.Id);
    }

    [Fact]
    public async Task A_customer_never_sees_another_customers_addresses()
    {
        var owner = await api.NewVisitor().SignUpAsync();
        await owner.SaveAddressAsync();
        var intruder = await api.NewVisitor().SignUpAsync();

        var book = await intruder.Http.GetFromJsonAsync<List<AddressDto>>("/api/v1/addresses", Visitor.Json, Ct);

        book.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_customer_cannot_ship_an_order_to_another_customers_address()
    {
        var owner = await api.NewVisitor().SignUpAsync();
        var ownersAddress = await owner.SaveAddressAsync();
        var intruder = await api.NewVisitor().SignUpAsync();
        await intruder.AddToBagAsync((await api.PieceAsync()).VariantId);

        var response = await intruder.Http.PostAsJsonAsync("/api/v1/checkout", new { addressId = ownersAddress.Id }, Visitor.Json, Ct);

        await response.ShouldHaveStatusAsync(HttpStatusCode.NotFound);
        (await api.QueryAsync((db, ct) => db.Orders.CountAsync(o => o.UserId == intruder.User!.Id, ct))).ShouldBe(0);
    }

    [Fact]
    public async Task A_customer_cannot_change_or_remove_a_piece_in_another_customers_bag()
    {
        var owner = await api.NewVisitor().SignUpAsync();
        var bag = await owner.AddToBagAsync((await api.PieceAsync()).VariantId, quantity: 2);
        var line = bag.Items.Single();
        var intruder = await api.NewVisitor().SignUpAsync();

        var change = await intruder.Http.PutAsJsonAsync($"/api/v1/cart/items/{line.Id}", new { quantity = 5 }, Visitor.Json, Ct);
        var remove = await intruder.Http.DeleteAsync($"/api/v1/cart/items/{line.Id}", Ct);

        await change.ShouldHaveStatusAsync(HttpStatusCode.NotFound);
        await remove.ShouldHaveStatusAsync(HttpStatusCode.NotFound);
        var stored = await api.QueryAsync((db, ct) => db.CartItems.SingleAsync(i => i.Id == line.Id, ct));
        stored.Quantity.ShouldBe(2);
    }

    [Fact]
    public async Task A_guest_cannot_reach_a_customers_bag_either()
    {
        var owner = await api.NewVisitor().SignUpAsync();
        var line = (await owner.AddToBagAsync((await api.PieceAsync()).VariantId)).Items.Single();
        var guest = api.NewVisitor();

        var remove = await guest.Http.DeleteAsync($"/api/v1/cart/items/{line.Id}", Ct);

        await remove.ShouldHaveStatusAsync(HttpStatusCode.NotFound);
        (await api.QueryAsync((db, ct) => db.CartItems.AnyAsync(i => i.Id == line.Id, ct))).ShouldBeTrue();
    }
}
