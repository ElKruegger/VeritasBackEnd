using LuxuryStore.Application.Common;
using LuxuryStore.Application.DTOs;
using LuxuryStore.Application.Exceptions;
using LuxuryStore.Application.Interfaces;
using LuxuryStore.Application.Services;
using LuxuryStore.Domain.Entities;
using LuxuryStore.Domain.Enums;
using Microsoft.Extensions.Logging.Abstractions;
using static LuxuryStore.UnitTests.TestHelpers;

namespace LuxuryStore.UnitTests.Application.Services;

/// <summary>
/// CheckoutService against substitute repositories and a fake payment
/// gateway: no database, no Stripe. The conditional UPDATEs themselves are
/// the repositories' job; here they are stubbed to say whether they won.
/// </summary>
public class CheckoutServiceTests
{
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IAddressRepository _addresses = Substitute.For<IAddressRepository>();
    private readonly ICartRepository _carts = Substitute.For<ICartRepository>();
    private readonly IProductRepository _products = Substitute.For<IProductRepository>();
    private readonly IOrderRepository _orders = Substitute.For<IOrderRepository>();
    private readonly IUnitOfWorkTransaction _transaction = Substitute.For<IUnitOfWorkTransaction>();
    private readonly IPaymentGateway _payments = Substitute.For<IPaymentGateway>();
    private readonly IImageUrlResolver _urls = Substitute.For<IImageUrlResolver>();
    private readonly IEmailService _emails = Substitute.For<IEmailService>();
    private readonly CheckoutService _sut;

    private static readonly Guid UserId = Guid.NewGuid();
    private readonly Address _address = new()
    {
        UserId = UserId,
        RecipientName = "Erick Krug",
        Line1 = "350 Fifth Avenue",
        City = "New York",
        State = "NY",
        PostalCode = "10118",
        Country = "US"
    };
    private readonly Cart _cart = new() { UserId = UserId };

    public CheckoutServiceTests()
    {
        _unitOfWork.Users.Returns(_users);
        _unitOfWork.Addresses.Returns(_addresses);
        _unitOfWork.Carts.Returns(_carts);
        _unitOfWork.Products.Returns(_products);
        _unitOfWork.Orders.Returns(_orders);
        _unitOfWork.BeginTransactionAsync(Arg.Any<CancellationToken>()).Returns(_transaction);

        _users.GetByIdAsync(UserId, Arg.Any<CancellationToken>())
            .Returns(new User { Id = UserId, Email = "erick@example.com", IsActive = true, EmailConfirmedAt = DateTime.UtcNow });
        _addresses.GetForUserAsync(UserId, _address.Id, Arg.Any<CancellationToken>()).Returns(_address);
        _carts.GetByUserIdAsync(UserId, Arg.Any<CancellationToken>()).Returns(_cart);
        _orders.GetPendingForUserAsync(UserId, Arg.Any<CancellationToken>()).Returns([]);
        _products.TryTakeStockAsync(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(true);
        _orders.TryCancelAsync(Arg.Any<Guid>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(true);
        _orders.TryMarkPaidAsync(Arg.Any<Guid>(), Arg.Any<string?>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(true);
        _payments.CreateSessionAsync(Arg.Any<PaymentSessionRequest>(), Arg.Any<CancellationToken>())
            .Returns(new PaymentSession("cs_test_1", "https://checkout.stripe.com/c/pay/cs_test_1"));
        _payments.ExpireSessionAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);
        _urls.Resolve(Arg.Any<string>(), Arg.Any<string>()).Returns(call => "https://img/" + call.ArgAt<string>(0));

        _sut = new CheckoutService(_unitOfWork, _payments, _urls, _emails, NullLogger<CheckoutService>.Instance);
    }

    private static CartItem Line(string name, decimal price, int quantity, int stock = 5, decimal? priceOverride = null)
    {
        var product = new Product
        {
            Name = name,
            Slug = name.ToLowerInvariant().Replace(' ', '-'),
            BasePrice = price,
            IsActive = true,
            Brand = new Brand { Name = "Persol" }
        };
        var variant = new ProductVariant
        {
            Sku = "SKU-" + name,
            VariantLabel = "52 mm",
            StockQuantity = stock,
            PriceOverride = priceOverride,
            IsActive = true,
            Product = product
        };
        product.Images.Add(new ProductImage { Path = name + ".jpg", AltText = name, SortOrder = 0 });
        return new CartItem { ProductVariant = variant, ProductVariantId = variant.Id, Quantity = quantity };
    }

    private void Bag(params CartItem[] lines) =>
        _carts.GetItemsWithDetailsAsync(_cart.Id, Arg.Any<CancellationToken>()).Returns(lines);

    private Task<CheckoutStartedDto> Start() =>
        _sut.StartAsync(UserId, new StartCheckoutDto { AddressId = _address.Id }, Ct);

    private static Order PendingOrder(params (Guid VariantId, int Quantity)[] lines)
    {
        var order = new Order { UserId = UserId, Number = "VR-TEST0001", Total = 520m, PaymentSessionId = "cs_old" };
        foreach (var (variantId, quantity) in lines)
            order.Items.Add(new OrderItem { ProductVariantId = variantId, Quantity = quantity });
        return order;
    }

    // ---- Starting a checkout ----------------------------------------------

    [Fact]
    public async Task A_checkout_holds_the_stock_saves_the_order_and_opens_the_payment_page()
    {
        var glasses = Line("714 Folding", 495m, quantity: 1);
        var scarf = Line("Cashmere Scarf", 90m, quantity: 2, priceOverride: 95m);
        Bag(glasses, scarf);
        Order? saved = null;
        await _orders.AddAsync(Arg.Do<Order>(o => saved = o), Arg.Any<CancellationToken>());

        var started = await Start();

        started.PaymentUrl.ShouldBe("https://checkout.stripe.com/c/pay/cs_test_1");
        saved.ShouldNotBeNull();
        started.OrderId.ShouldBe(saved.Id);
        saved.Status.ShouldBe(OrderStatus.PendingPayment);
        saved.Subtotal.ShouldBe(495m + 2 * 95m);  // the variant's own price wins
        saved.ShippingCost.ShouldBe(0m);           // over the free-shipping threshold
        saved.Total.ShouldBe(685m);
        saved.ShippingAddress.RecipientName.ShouldBe("Erick Krug");
        saved.Items.Count.ShouldBe(2);
        saved.Items.ShouldContain(i => i.ProductName == "Cashmere Scarf" && i.Sku == "SKU-Cashmere Scarf" && i.LineTotal == 190m);

        await _products.Received(1).TryTakeStockAsync(glasses.ProductVariantId, 1, Arg.Any<CancellationToken>());
        await _products.Received(1).TryTakeStockAsync(scarf.ProductVariantId, 2, Arg.Any<CancellationToken>());
        await _transaction.Received(1).CommitAsync(Arg.Any<CancellationToken>());
        await _payments.Received(1).CreateSessionAsync(
            Arg.Is<PaymentSessionRequest>(r =>
                r.OrderId == saved.Id &&
                r.CustomerEmail == "erick@example.com" &&
                r.ShippingCost == 0m &&
                r.ExpiresAt == saved.ReservedUntil &&
                r.Lines.Count == 2),
            Arg.Any<CancellationToken>());
        await _orders.Received(1).SetPaymentSessionAsync(saved.Id, "cs_test_1", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Stock_is_taken_in_variant_id_order_so_two_checkouts_cant_deadlock()
    {
        var lines = Enumerable.Range(0, 5).Select(i => Line("Piece " + i, 100m, 1)).ToArray();
        Bag(lines);
        var taken = new List<Guid>();
        _products.TryTakeStockAsync(Arg.Do<Guid>(taken.Add), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(true);

        await Start();

        taken.ShouldBe(lines.Select(l => l.ProductVariantId).Order());
    }

    [Fact]
    public async Task Shipping_is_charged_below_the_threshold()
    {
        Bag(Line("Pocket Square", 120m, 1));
        Order? saved = null;
        await _orders.AddAsync(Arg.Do<Order>(o => saved = o), Arg.Any<CancellationToken>());

        await Start();

        saved!.ShippingCost.ShouldBe(CheckoutRules.StandardShippingCost);
        saved.Total.ShouldBe(120m + CheckoutRules.StandardShippingCost);
    }

    [Fact]
    public async Task A_customer_whose_email_is_not_confirmed_cant_check_out()
    {
        Bag(Line("714 Folding", 495m, 1));
        _users.GetByIdAsync(UserId, Arg.Any<CancellationToken>())
            .Returns(new User { Id = UserId, Email = "erick@example.com", IsActive = true });

        var ex = await Should.ThrowAsync<ForbiddenException>(Start);

        ex.Message.ShouldBe(CheckoutService.EmailNotConfirmedMessage);
        await _products.DidNotReceiveWithAnyArgs().TryTakeStockAsync(default, default, Ct);
        await _payments.DidNotReceiveWithAnyArgs().CreateSessionAsync(default!, Ct);
    }

    [Fact]
    public async Task An_empty_bag_cant_be_checked_out()
    {
        Bag();

        var ex = await Should.ThrowAsync<ConflictException>(Start);
        ex.Message.ShouldBe("Your bag is empty.");
        await _payments.DidNotReceiveWithAnyArgs().CreateSessionAsync(default!, Ct);
    }

    [Fact]
    public async Task A_bag_with_a_line_over_the_stock_is_sent_back_to_be_reviewed()
    {
        Bag(Line("714 Folding", 495m, quantity: 3, stock: 2));

        await Should.ThrowAsync<ConflictException>(Start);
        await _products.DidNotReceiveWithAnyArgs().TryTakeStockAsync(default, default, Ct);
    }

    [Fact]
    public async Task Someone_elses_address_is_not_found()
    {
        Bag(Line("714 Folding", 495m, 1));

        await Should.ThrowAsync<NotFoundException>(() =>
            _sut.StartAsync(UserId, new StartCheckoutDto { AddressId = Guid.NewGuid() }, Ct));
    }

    [Fact]
    public async Task When_a_piece_sells_out_meanwhile_nothing_is_saved_and_no_page_is_opened()
    {
        Bag(Line("714 Folding", 495m, 1));
        _products.TryTakeStockAsync(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(false);

        var ex = await Should.ThrowAsync<ConflictException>(Start);

        ex.Message.ShouldContain("sold out while you were checking out");
        await _orders.DidNotReceiveWithAnyArgs().AddAsync(default!, Ct);
        await _transaction.DidNotReceive().CommitAsync(Arg.Any<CancellationToken>()); // disposed uncommitted = rolled back
        await _payments.DidNotReceiveWithAnyArgs().CreateSessionAsync(default!, Ct);
    }

    [Fact]
    public async Task When_the_payment_provider_fails_the_order_is_cancelled_and_its_stock_returned()
    {
        var line = Line("714 Folding", 495m, 1);
        Bag(line);
        _payments.CreateSessionAsync(Arg.Any<PaymentSessionRequest>(), Arg.Any<CancellationToken>())
            .Returns<PaymentSession>(_ => throw new HttpRequestException("Stripe is down"));

        await Should.ThrowAsync<PaymentUnavailableException>(Start);

        await _orders.Received(1).TryCancelAsync(Arg.Any<Guid>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
        await _products.Received(1).ReturnStockAsync(line.ProductVariantId, 1, Arg.Any<CancellationToken>());
        await _orders.DidNotReceiveWithAnyArgs().SetPaymentSessionAsync(default, default!, Ct);
    }

    [Fact]
    public async Task Starting_again_closes_the_previous_payment_page_and_gives_its_stock_back()
    {
        var line = Line("714 Folding", 495m, 1);
        Bag(line);
        var previous = PendingOrder((line.ProductVariantId, 1));
        _orders.GetPendingForUserAsync(UserId, Arg.Any<CancellationToken>()).Returns([previous]);

        await Start();

        await _payments.Received(1).ExpireSessionAsync("cs_old", Arg.Any<CancellationToken>());
        await _orders.Received(1).TryCancelAsync(previous.Id, Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
        await _products.Received(1).ReturnStockAsync(line.ProductVariantId, 1, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_previous_payment_that_went_through_meanwhile_is_not_cancelled()
    {
        Bag(Line("714 Folding", 495m, 1));
        var previous = PendingOrder((Guid.NewGuid(), 1));
        _orders.GetPendingForUserAsync(UserId, Arg.Any<CancellationToken>()).Returns([previous]);
        _payments.ExpireSessionAsync("cs_old", Arg.Any<CancellationToken>()).Returns(false); // already paid

        await Should.ThrowAsync<ConflictException>(Start);

        await _orders.DidNotReceiveWithAnyArgs().TryCancelAsync(default, default, Ct);
        await _orders.DidNotReceiveWithAnyArgs().AddAsync(default!, Ct);
    }

    // ---- Payment notifications --------------------------------------------

    private Order KnownOrder(params (Guid VariantId, int Quantity)[] lines)
    {
        var order = PendingOrder(lines);
        order.PaymentSessionId = "cs_test_1";
        _orders.GetWithItemsAsync(order.Id, Arg.Any<CancellationToken>()).Returns(order);
        return order;
    }

    private static PaymentEvent Paid(Order order, long? cents = null) =>
        new(PaymentEventKind.Paid, "evt_1", "cs_test_1", order.Id, cents ?? CheckoutRules.ToCents(order.Total), "pi_1");

    [Fact]
    public async Task A_payment_marks_the_order_paid_and_takes_its_pieces_out_of_the_bag()
    {
        var variantId = Guid.NewGuid();
        var order = KnownOrder((variantId, 1));

        await _sut.HandlePaymentEventAsync(Paid(order), Ct);

        await _orders.Received(1).TryMarkPaidAsync(order.Id, "pi_1", Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
        await _carts.Received(1).RemoveVariantsFromUserCartAsync(
            UserId, Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { variantId })), Arg.Any<CancellationToken>());
        await _emails.Received(1).SendOrderReceiptAsync(
            Arg.Is<User>(u => u.Id == UserId), order, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_repeated_payment_notification_changes_nothing()
    {
        var order = KnownOrder((Guid.NewGuid(), 1));
        _orders.TryMarkPaidAsync(order.Id, Arg.Any<string?>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(false); // the first delivery already won

        await _sut.HandlePaymentEventAsync(Paid(order), Ct);

        await _carts.DidNotReceiveWithAnyArgs().RemoveVariantsFromUserCartAsync(default, default!, Ct);
        await _emails.DidNotReceiveWithAnyArgs().SendOrderReceiptAsync(default!, default!, Ct);
    }

    [Fact]
    public async Task A_payment_for_another_amount_is_left_for_review()
    {
        var order = KnownOrder((Guid.NewGuid(), 1));

        await _sut.HandlePaymentEventAsync(Paid(order, cents: 100), Ct);

        await _orders.DidNotReceiveWithAnyArgs().TryMarkPaidAsync(default, default, default, Ct);
    }

    [Fact]
    public async Task An_expired_payment_page_cancels_the_order_and_returns_its_stock_once()
    {
        var variantId = Guid.NewGuid();
        var order = KnownOrder((variantId, 2));
        var expired = new PaymentEvent(PaymentEventKind.Abandoned, "evt_2", "cs_test_1", order.Id);
        // The first delivery cancels; a repeated one finds it already cancelled.
        _orders.TryCancelAsync(order.Id, Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(true, false);

        await _sut.HandlePaymentEventAsync(expired, Ct);
        await _sut.HandlePaymentEventAsync(expired, Ct);

        await _products.Received(1).ReturnStockAsync(variantId, 2, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(PaymentEventKind.Other)]
    [InlineData(PaymentEventKind.Paid)]
    public async Task Events_that_name_no_order_of_ours_are_acknowledged_and_ignored(PaymentEventKind kind)
    {
        await _sut.HandlePaymentEventAsync(new PaymentEvent(kind, "evt_3", "cs_x", Guid.NewGuid(), 100), Ct);

        await _orders.DidNotReceiveWithAnyArgs().TryMarkPaidAsync(default, default, default, Ct);
        await _orders.DidNotReceiveWithAnyArgs().TryCancelAsync(default, default, Ct);
    }

    [Fact]
    public async Task An_event_for_an_older_payment_page_of_the_order_is_ignored()
    {
        var order = KnownOrder((Guid.NewGuid(), 1));

        await _sut.HandlePaymentEventAsync(Paid(order) with { SessionId = "cs_other" }, Ct);

        await _orders.DidNotReceiveWithAnyArgs().TryMarkPaidAsync(default, default, default, Ct);
    }

    // ---- Safety net ------------------------------------------------------

    [Fact]
    public async Task Expired_orders_are_cancelled_unless_their_page_was_paid_meanwhile()
    {
        var abandoned = PendingOrder((Guid.NewGuid(), 1));
        abandoned.PaymentSessionId = "cs_abandoned";
        var paidLate = PendingOrder((Guid.NewGuid(), 1));
        paidLate.PaymentSessionId = "cs_paid";
        _orders.GetExpiredPendingAsync(Arg.Any<DateTime>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns([abandoned, paidLate]);
        _payments.ExpireSessionAsync("cs_paid", Arg.Any<CancellationToken>()).Returns(false);

        var cancelled = await _sut.CancelExpiredOrdersAsync(Ct);

        cancelled.ShouldBe(1);
        await _orders.Received(1).TryCancelAsync(abandoned.Id, Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
        await _orders.DidNotReceive().TryCancelAsync(paidLate.Id, Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task One_order_the_provider_cant_answer_for_doesnt_hold_up_the_others()
    {
        var failing = PendingOrder((Guid.NewGuid(), 1));
        failing.PaymentSessionId = "cs_failing";
        var fine = PendingOrder((Guid.NewGuid(), 1));
        fine.PaymentSessionId = "cs_fine";
        _orders.GetExpiredPendingAsync(Arg.Any<DateTime>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns([failing, fine]);
        _payments.ExpireSessionAsync("cs_failing", Arg.Any<CancellationToken>())
            .Returns<bool>(_ => throw new HttpRequestException("timeout"));

        var cancelled = await _sut.CancelExpiredOrdersAsync(Ct);

        cancelled.ShouldBe(1);
        await _orders.Received(1).TryCancelAsync(fine.Id, Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
    }
}
