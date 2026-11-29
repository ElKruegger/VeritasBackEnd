using LuxuryStore.Application.Common;
using LuxuryStore.Domain.Entities;

namespace LuxuryStore.UnitTests.Application.Common;

public class CartRulesTests
{
    private static ProductVariant Variant(int stock, bool active = true, bool productActive = true) => new()
    {
        StockQuantity = stock,
        IsActive = active,
        Product = new Product { IsActive = productActive }
    };

    [Theory]
    [InlineData(3, 3)]
    [InlineData(50, CartRules.MaxQuantityPerItem)]
    [InlineData(0, 0)]
    public void A_line_holds_at_most_the_stock_and_never_more_than_ten(int stock, int expected)
    {
        CartRules.Limit(Variant(stock)).ShouldBe(expected);
    }

    [Fact]
    public void A_withdrawn_size_or_product_cannot_be_in_a_bag()
    {
        CartRules.Limit(Variant(5, active: false)).ShouldBe(0);
        CartRules.Limit(Variant(5, productActive: false)).ShouldBe(0);
        CartRules.IsBuyable(Variant(5, productActive: false)).ShouldBeFalse();
    }

    [Fact]
    public void Asking_for_more_than_is_left_names_how_many_are_left()
    {
        CartRules.QuantityProblem(4, Variant(3)).ShouldBe("Only 3 left in this size.");
        CartRules.QuantityProblem(3, Variant(3)).ShouldBeNull();
    }

    [Fact]
    public void Asking_for_more_than_ten_names_the_per_piece_limit()
    {
        CartRules.QuantityProblem(11, Variant(50)).ShouldBe("You can have up to 10 of each piece in your bag.");
    }

    [Fact]
    public void A_sold_out_size_is_reported_as_sold_out()
    {
        CartRules.QuantityProblem(1, Variant(0)).ShouldBe("This size is sold out.");
    }

    [Theory]
    [InlineData(2, 3, 10, 5)]  // quantities add up
    [InlineData(8, 5, 10, 10)] // within the limit
    [InlineData(4, 2, 3, 4)]   // already over the limit: left as it is, never raised
    public void Merging_a_guest_line_adds_quantities_within_the_limit(int existing, int incoming, int limit, int expected)
    {
        CartRules.MergedQuantity(existing, incoming, limit).ShouldBe(expected);
    }

    [Fact]
    public void Guest_tokens_are_random_and_only_their_hash_is_stored()
    {
        var (token, hash) = CartRules.NewGuestToken();
        var (other, _) = CartRules.NewGuestToken();

        token.ShouldNotBe(other);
        token.Length.ShouldBeGreaterThanOrEqualTo(43); // 32 random bytes, base64url
        hash.ShouldBe(CartRules.HashGuestToken(token));
        hash.ShouldNotContain(token);
    }
}
