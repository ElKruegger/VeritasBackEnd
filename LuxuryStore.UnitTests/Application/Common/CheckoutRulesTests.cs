using LuxuryStore.Application.Common;

namespace LuxuryStore.UnitTests.Application.Common;

public class CheckoutRulesTests
{
    [Theory]
    [InlineData(0, 0)]        // empty bag: nothing to ship
    [InlineData(120, 25)]
    [InlineData(499.99, 25)]
    [InlineData(500, 0)]      // the threshold itself ships free
    [InlineData(2450, 0)]
    public void Shipping_is_free_from_the_threshold_and_flat_below_it(decimal subtotal, decimal expected)
    {
        CheckoutRules.ShippingCostFor(subtotal).ShouldBe(expected);
    }

    [Theory]
    [InlineData(495, 49500)]
    [InlineData(0.1, 10)]
    [InlineData(19.995, 2000)] // halves round away from zero, never down
    public void Amounts_become_whole_cents(decimal amount, long cents)
    {
        CheckoutRules.ToCents(amount).ShouldBe(cents);
    }

    [Fact]
    public void Order_numbers_are_readable_and_random()
    {
        var numbers = Enumerable.Range(0, 200).Select(_ => CheckoutRules.NewOrderNumber()).ToList();

        numbers.ShouldAllBe(n => System.Text.RegularExpressions.Regex.IsMatch(n, "^VR-[0-9A-HJKMNP-TV-Z]{8}$"));
        numbers.Distinct().Count().ShouldBe(numbers.Count);
    }

    [Fact]
    public void Stock_is_held_longer_than_the_shortest_payment_page_Stripe_accepts()
    {
        CheckoutRules.ReservationLifetime.ShouldBeGreaterThan(TimeSpan.FromMinutes(30));
    }
}
