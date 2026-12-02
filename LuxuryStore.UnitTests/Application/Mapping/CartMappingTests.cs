using LuxuryStore.Application.Interfaces;
using LuxuryStore.Application.Mapping;
using LuxuryStore.Domain.Entities;

namespace LuxuryStore.UnitTests.Application.Mapping;

public class CartMappingTests
{
    private readonly IImageUrlResolver _urls = Substitute.For<IImageUrlResolver>();

    public CartMappingTests() =>
        _urls.Resolve(Arg.Any<string>(), Arg.Any<string>()).Returns(call => "https://img/" + call.ArgAt<string>(0));

    private static CartItem Line(decimal basePrice, decimal? priceOverride, int quantity, int stock)
    {
        var product = new Product { Name = "Oxford", Slug = "oxford", BasePrice = basePrice, IsActive = true, Brand = new Brand { Name = "Crockett & Jones" } };
        var variant = new ProductVariant { VariantLabel = "UK 9", PriceOverride = priceOverride, StockQuantity = stock, IsActive = true, Product = product };
        product.Images.Add(new ProductImage { Path = "shared.jpg", SortOrder = 1 });
        product.Images.Add(new ProductImage { Path = "this-size.jpg", SortOrder = 2, VariantId = variant.Id });
        return new CartItem { ProductVariant = variant, ProductVariantId = variant.Id, Quantity = quantity };
    }

    [Fact]
    public void Totals_use_todays_price_including_a_size_specific_price()
    {
        var cart = new[] { Line(450m, null, 2, 10), Line(450m, 495m, 1, 10) }.ToCartDto(_urls);

        cart.Items[0].LineTotal.ShouldBe(900m);
        cart.Items[1].UnitPrice.ShouldBe(495m);
        cart.Subtotal.ShouldBe(1395m);
        cart.ShippingCost.ShouldBe(0m); // over the free-shipping threshold
        cart.Total.ShouldBe(1395m);
        cart.ItemCount.ShouldBe(3);
        cart.HasUnavailableItems.ShouldBeFalse();
    }

    [Fact]
    public void A_small_bag_shows_what_shipping_will_cost()
    {
        var cart = new[] { Line(120m, null, 1, 10) }.ToCartDto(_urls);

        cart.ShippingCost.ShouldBe(25m);
        cart.Total.ShouldBe(145m);
    }

    [Fact]
    public void An_empty_bag_costs_nothing_to_ship()
    {
        var cart = Array.Empty<CartItem>().ToCartDto(_urls);

        cart.ShippingCost.ShouldBe(0m);
        cart.Total.ShouldBe(0m);
    }

    [Fact]
    public void A_line_with_fewer_left_than_its_quantity_is_flagged_not_changed()
    {
        var cart = new[] { Line(450m, null, 5, 2) }.ToCartDto(_urls);

        cart.Items[0].Quantity.ShouldBe(5);
        cart.Items[0].MaxQuantity.ShouldBe(2);
        cart.Items[0].IsAvailable.ShouldBeFalse();
        cart.HasUnavailableItems.ShouldBeTrue();
    }

    [Fact]
    public void The_image_of_the_chosen_size_is_preferred()
    {
        var cart = new[] { Line(450m, null, 1, 3) }.ToCartDto(_urls);

        cart.Items[0].ImageUrl.ShouldBe("https://img/this-size.jpg");
        cart.Items[0].Size.ShouldBe("UK 9");
        cart.Items[0].BrandName.ShouldBe("Crockett & Jones");
    }
}
