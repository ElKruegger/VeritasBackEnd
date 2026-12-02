using LuxuryStore.Application.Interfaces;
using LuxuryStore.Application.Mapping;
using LuxuryStore.Domain.Entities;
using LuxuryStore.Domain.Enums;

namespace LuxuryStore.UnitTests.Application.Mapping;

public class OrderMappingTests
{
    private readonly IImageUrlResolver _urls = Substitute.For<IImageUrlResolver>();

    public OrderMappingTests() =>
        _urls.Resolve(Arg.Any<string>(), Arg.Any<string>()).Returns(call => "https://img/" + call.ArgAt<string>(0));

    private static Order PaidOrder()
    {
        var order = new Order
        {
            Number = "VR-7K2M9QXD",
            Status = OrderStatus.Paid,
            Subtotal = 585m,
            ShippingCost = 0m,
            Total = 585m,
            ShippingAddress = new ShippingAddress { RecipientName = "Erick Krug", Line1 = "350 Fifth Avenue", City = "New York", State = "NY", PostalCode = "10118", Country = "US" }
        };
        order.Items.Add(new OrderItem { ProductName = "714 Folding", Size = "52 mm", ImagePath = "glasses.jpg", ImageAltText = "Front", UnitPrice = 495m, Quantity = 1, LineTotal = 495m, CreatedAt = DateTime.UtcNow.AddSeconds(-1) });
        order.Items.Add(new OrderItem { ProductName = "Pocket Square", Size = "One size", UnitPrice = 45m, Quantity = 2, LineTotal = 90m, CreatedAt = DateTime.UtcNow });
        return order;
    }

    [Fact]
    public void An_order_shows_what_was_copied_into_it()
    {
        var dto = PaidOrder().ToDto(_urls);

        dto.Number.ShouldBe("VR-7K2M9QXD");
        dto.Status.ShouldBe(OrderStatus.Paid);
        dto.ShippingAddress.RecipientName.ShouldBe("Erick Krug");
        dto.Items.Select(i => i.ProductName).ShouldBe(["714 Folding", "Pocket Square"]);
        dto.Items[0].ImageUrl.ShouldBe("https://img/glasses.jpg");
        dto.Items[1].ImageUrl.ShouldBeNull(); // a line saved without an image stays without one
    }

    [Fact]
    public void The_history_line_counts_pieces_and_shows_the_first_one()
    {
        var summary = PaidOrder().ToSummaryDto(_urls);

        summary.ItemCount.ShouldBe(3);
        summary.Total.ShouldBe(585m);
        summary.ImageUrl.ShouldBe("https://img/glasses.jpg");
    }
}
