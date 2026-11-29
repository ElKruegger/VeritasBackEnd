using LuxuryStore.Application.Common;
using LuxuryStore.Application.DTOs;
using LuxuryStore.Application.Exceptions;
using LuxuryStore.Application.Interfaces;
using LuxuryStore.Application.Services;
using LuxuryStore.Domain.Entities;
using static LuxuryStore.UnitTests.TestHelpers;

namespace LuxuryStore.UnitTests.Application.Services;

/// <summary>CartService against substitute repositories (no database).</summary>
public class CartServiceTests
{
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly ICartRepository _carts = Substitute.For<ICartRepository>();
    private readonly IProductRepository _products = Substitute.For<IProductRepository>();
    private readonly IImageUrlResolver _urls = Substitute.For<IImageUrlResolver>();
    private readonly CartService _sut;

    private static readonly Guid UserId = Guid.NewGuid();

    public CartServiceTests()
    {
        _unitOfWork.Carts.Returns(_carts);
        _unitOfWork.Products.Returns(_products);
        _carts.GetItemsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns([]);
        _carts.GetItemsWithDetailsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns([]);
        _sut = new CartService(_unitOfWork, _urls);
    }

    private ProductVariant Variant(int stock = 5, bool active = true)
    {
        var variant = new ProductVariant
        {
            StockQuantity = stock,
            IsActive = active,
            VariantLabel = "UK 9",
            Product = new Product { Name = "Oxford", BasePrice = 450m, Brand = new Brand { Name = "Crockett & Jones" } }
        };
        variant.ProductId = variant.Product.Id;
        _products.GetVariantWithProductAsync(variant.Id, Arg.Any<CancellationToken>()).Returns(variant);
        return variant;
    }

    private Cart UserCart(params CartItem[] items)
    {
        var cart = new Cart { UserId = UserId };
        _carts.GetByUserIdAsync(UserId, Arg.Any<CancellationToken>()).Returns(cart);
        _carts.GetItemsAsync(cart.Id, Arg.Any<CancellationToken>()).Returns(items);
        return cart;
    }

    [Fact]
    public async Task A_guest_without_a_bag_sees_an_empty_one_and_nothing_is_created()
    {
        var cart = await _sut.GetAsync(CartOwner.ForGuest(null), Ct);

        cart.Items.ShouldBeEmpty();
        cart.ItemCount.ShouldBe(0);
        await _carts.DidNotReceiveWithAnyArgs().AddAsync(default!, Ct);
    }

    [Fact]
    public async Task The_first_add_of_a_guest_creates_a_bag_and_hands_back_its_new_token()
    {
        var variant = Variant();
        Cart? created = null;
        await _carts.AddAsync(Arg.Do<Cart>(c => created = c), Arg.Any<CancellationToken>());

        var change = await _sut.AddItemAsync(CartOwner.ForGuest(null), new AddCartItemDto { VariantId = variant.Id, Quantity = 2 }, Ct);

        change.NewGuestToken.ShouldNotBeNull();
        created.ShouldNotBeNull();
        created.UserId.ShouldBeNull();
        created.GuestTokenHash.ShouldBe(CartRules.HashGuestToken(change.NewGuestToken));
        _carts.Received(1).AddItem(Arg.Is<CartItem>(i => i.ProductVariantId == variant.Id && i.Quantity == 2));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_guest_token_that_matches_no_bag_is_never_reused_for_a_new_one()
    {
        var variant = Variant();

        var change = await _sut.AddItemAsync(CartOwner.ForGuest("token-chosen-by-the-client"),
            new AddCartItemDto { VariantId = variant.Id, Quantity = 1 }, Ct);

        change.NewGuestToken.ShouldNotBeNull();
        change.NewGuestToken.ShouldNotBe("token-chosen-by-the-client");
    }

    [Fact]
    public async Task Adding_a_piece_already_in_the_bag_raises_its_quantity()
    {
        var variant = Variant(stock: 5);
        var line = new CartItem { ProductVariantId = variant.Id, Quantity = 2 };
        UserCart(line);

        var change = await _sut.AddItemAsync(CartOwner.ForUser(UserId), new AddCartItemDto { VariantId = variant.Id, Quantity = 1 }, Ct);

        change.NewGuestToken.ShouldBeNull();
        line.Quantity.ShouldBe(3);
        _carts.Received(1).UpdateItem(line);
        _carts.DidNotReceiveWithAnyArgs().AddItem(default!);
    }

    [Fact]
    public async Task Adding_more_than_is_left_is_refused_and_nothing_is_saved()
    {
        var variant = Variant(stock: 2);
        UserCart(new CartItem { ProductVariantId = variant.Id, Quantity = 2 });

        var error = await Should.ThrowAsync<ConflictException>(() =>
            _sut.AddItemAsync(CartOwner.ForUser(UserId), new AddCartItemDto { VariantId = variant.Id, Quantity = 1 }, Ct));

        error.Message.ShouldBe("Only 2 left in this size.");
        await _unitOfWork.DidNotReceiveWithAnyArgs().SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task A_withdrawn_piece_cannot_be_added()
    {
        var variant = Variant(active: false);

        await Should.ThrowAsync<NotFoundException>(() =>
            _sut.AddItemAsync(CartOwner.ForUser(UserId), new AddCartItemDto { VariantId = variant.Id, Quantity = 1 }, Ct));
    }

    [Fact]
    public async Task An_item_of_someone_elses_bag_is_not_found()
    {
        UserCart(new CartItem { Quantity = 1 });

        await Should.ThrowAsync<NotFoundException>(() =>
            _sut.UpdateItemAsync(CartOwner.ForUser(UserId), Guid.NewGuid(), new UpdateCartItemDto { Quantity = 2 }, Ct));
        await Should.ThrowAsync<NotFoundException>(() =>
            _sut.RemoveItemAsync(CartOwner.ForUser(UserId), Guid.NewGuid(), Ct));
    }

    [Fact]
    public async Task Lowering_a_line_that_is_over_the_stock_is_allowed()
    {
        var variant = Variant(stock: 2);
        var line = new CartItem { ProductVariantId = variant.Id, Quantity = 5 };
        UserCart(line);

        await _sut.UpdateItemAsync(CartOwner.ForUser(UserId), line.Id, new UpdateCartItemDto { Quantity = 2 }, Ct);

        line.Quantity.ShouldBe(2);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Signing_in_moves_the_guest_bag_into_the_account_and_deletes_it()
    {
        const string guestToken = "guest-token";
        var guestCart = new Cart { GuestTokenHash = CartRules.HashGuestToken(guestToken) };
        _carts.GetByGuestTokenHashAsync(guestCart.GuestTokenHash, Arg.Any<CancellationToken>()).Returns(guestCart);

        var shared = Variant(stock: 10);
        var newOne = Variant(stock: 10);
        var soldOut = Variant(stock: 0);
        _carts.GetItemsWithDetailsAsync(guestCart.Id, Arg.Any<CancellationToken>()).Returns(
        [
            new CartItem { ProductVariantId = shared.Id, ProductVariant = shared, Quantity = 3 },
            new CartItem { ProductVariantId = newOne.Id, ProductVariant = newOne, Quantity = 1 },
            new CartItem { ProductVariantId = soldOut.Id, ProductVariant = soldOut, Quantity = 1 }
        ]);
        var userLine = new CartItem { ProductVariantId = shared.Id, Quantity = 2 };
        UserCart(userLine);

        await _sut.MergeGuestCartAsync(UserId, guestToken, Ct);

        userLine.Quantity.ShouldBe(5);
        _carts.Received(1).AddItem(Arg.Is<CartItem>(i => i.ProductVariantId == newOne.Id && i.Quantity == 1));
        _carts.DidNotReceive().AddItem(Arg.Is<CartItem>(i => i.ProductVariantId == soldOut.Id));
        _carts.Received(1).Remove(guestCart);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Signing_in_without_a_guest_bag_changes_nothing()
    {
        await _sut.MergeGuestCartAsync(UserId, "unknown-token", Ct);

        await _unitOfWork.DidNotReceiveWithAnyArgs().SaveChangesAsync(Ct);
    }
}
