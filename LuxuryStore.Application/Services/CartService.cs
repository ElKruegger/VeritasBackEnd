using LuxuryStore.Application.Common;
using LuxuryStore.Application.DTOs;
using LuxuryStore.Application.Exceptions;
using LuxuryStore.Application.Interfaces;
using LuxuryStore.Application.Mapping;
using LuxuryStore.Domain.Entities;

namespace LuxuryStore.Application.Services;

/// <summary>
/// The shopping bag. Every change ends with one SaveChangesAsync and returns
/// the whole bag recomputed, so the storefront never totals anything itself.
///
/// Stock is checked but not reserved: two people may hold the last piece in
/// their bags, and whoever pays first gets it. Reserving happens at checkout.
/// </summary>
public class CartService(IUnitOfWork unitOfWork, IImageUrlResolver urls) : ICartService
{
    private const string ItemNotFound = "This item is not in your bag.";

    public async Task<CartDto> GetAsync(CartOwner owner, CancellationToken cancellationToken = default)
    {
        var cart = await FindAsync(owner, cancellationToken);
        return cart is null ? new CartDto() : await BuildDtoAsync(cart.Id, cancellationToken);
    }

    public async Task<CartChange> AddItemAsync(CartOwner owner, AddCartItemDto dto, CancellationToken cancellationToken = default)
    {
        var variant = await unitOfWork.Products.GetVariantWithProductAsync(dto.VariantId, cancellationToken);
        if (variant is null || !variant.IsActive || !variant.Product.IsActive)
            throw new NotFoundException("This piece is no longer available.");

        var cart = await FindAsync(owner, cancellationToken);
        string? newGuestToken = null;
        var isNew = cart is null;
        if (cart is null)
            (cart, newGuestToken) = await CreateAsync(owner, cancellationToken);

        var items = isNew ? [] : await unitOfWork.Carts.GetItemsAsync(cart.Id, cancellationToken);
        var existing = items.FirstOrDefault(i => i.ProductVariantId == variant.Id);
        var quantity = (existing?.Quantity ?? 0) + dto.Quantity;

        if (CartRules.QuantityProblem(quantity, variant) is { } problem)
            throw new ConflictException(problem);

        if (existing is null)
        {
            unitOfWork.Carts.AddItem(new CartItem { CartId = cart.Id, ProductVariantId = variant.Id, Quantity = quantity });
        }
        else
        {
            existing.Quantity = quantity;
            existing.UpdatedAt = DateTime.UtcNow;
            unitOfWork.Carts.UpdateItem(existing);
        }

        Touch(cart, isNew);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new CartChange(await BuildDtoAsync(cart.Id, cancellationToken), newGuestToken);
    }

    public async Task<CartDto> UpdateItemAsync(CartOwner owner, Guid itemId, UpdateCartItemDto dto, CancellationToken cancellationToken = default)
    {
        var (cart, item) = await FindItemAsync(owner, itemId, cancellationToken);

        var variant = await unitOfWork.Products.GetVariantWithProductAsync(item.ProductVariantId, cancellationToken)
            ?? throw new NotFoundException(ItemNotFound);

        // Lowering the quantity of a line that is over the limit is how the
        // customer fixes it, so only the new quantity is checked.
        if (CartRules.QuantityProblem(dto.Quantity, variant) is { } problem)
            throw new ConflictException(problem);

        item.Quantity = dto.Quantity;
        item.UpdatedAt = DateTime.UtcNow;
        unitOfWork.Carts.UpdateItem(item);

        Touch(cart, isNew: false);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await BuildDtoAsync(cart.Id, cancellationToken);
    }

    public async Task<CartDto> RemoveItemAsync(CartOwner owner, Guid itemId, CancellationToken cancellationToken = default)
    {
        var (cart, item) = await FindItemAsync(owner, itemId, cancellationToken);

        unitOfWork.Carts.RemoveItem(item);
        Touch(cart, isNew: false);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await BuildDtoAsync(cart.Id, cancellationToken);
    }

    public async Task MergeGuestCartAsync(Guid userId, string guestToken, CancellationToken cancellationToken = default)
    {
        var guestCart = await unitOfWork.Carts.GetByGuestTokenHashAsync(CartRules.HashGuestToken(guestToken), cancellationToken);
        if (guestCart is null) return;

        var guestItems = await unitOfWork.Carts.GetItemsWithDetailsAsync(guestCart.Id, cancellationToken);

        var userCart = await unitOfWork.Carts.GetByUserIdAsync(userId, cancellationToken);
        var isNew = userCart is null;
        if (userCart is null)
            (userCart, _) = await CreateAsync(CartOwner.ForUser(userId), cancellationToken);

        var userItems = isNew ? [] : await unitOfWork.Carts.GetItemsAsync(userCart.Id, cancellationToken);

        foreach (var guestItem in guestItems)
        {
            // Sold out or withdrawn since: nothing to carry over.
            var limit = CartRules.Limit(guestItem.ProductVariant);
            if (limit == 0) continue;

            var existing = userItems.FirstOrDefault(i => i.ProductVariantId == guestItem.ProductVariantId);
            if (existing is null)
            {
                unitOfWork.Carts.AddItem(new CartItem
                {
                    CartId = userCart.Id,
                    ProductVariantId = guestItem.ProductVariantId,
                    Quantity = Math.Min(guestItem.Quantity, limit)
                });
            }
            else
            {
                var merged = CartRules.MergedQuantity(existing.Quantity, guestItem.Quantity, limit);
                if (merged == existing.Quantity) continue;
                existing.Quantity = merged;
                existing.UpdatedAt = DateTime.UtcNow;
                unitOfWork.Carts.UpdateItem(existing);
            }
        }

        // Its lines go with it (cascade in the database).
        unitOfWork.Carts.Remove(guestCart);
        Touch(userCart, isNew);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private Task<Cart?> FindAsync(CartOwner owner, CancellationToken cancellationToken)
    {
        if (owner.UserId is { } userId)
            return unitOfWork.Carts.GetByUserIdAsync(userId, cancellationToken);
        if (!string.IsNullOrEmpty(owner.GuestToken))
            return unitOfWork.Carts.GetByGuestTokenHashAsync(CartRules.HashGuestToken(owner.GuestToken), cancellationToken);
        return Task.FromResult<Cart?>(null);
    }

    /// <summary>
    /// A new bag for the owner. A guest always gets a NEW token, even if the
    /// request carried one that matched nothing (an expired bag): a token is
    /// only ever chosen by the server, so a visitor can't be handed a bag
    /// someone else picked the key of.
    /// </summary>
    private async Task<(Cart Cart, string? GuestToken)> CreateAsync(CartOwner owner, CancellationToken cancellationToken)
    {
        var cart = new Cart();
        string? token = null;

        if (owner.UserId is { } userId)
            cart.UserId = userId;
        else
            (token, cart.GuestTokenHash) = CartRules.NewGuestToken();

        await unitOfWork.Carts.AddAsync(cart, cancellationToken);
        return (cart, token);
    }

    private async Task<(Cart Cart, CartItem Item)> FindItemAsync(CartOwner owner, Guid itemId, CancellationToken cancellationToken)
    {
        // Looked up inside the owner's bag only: an item id from someone
        // else's bag is "not found", never theirs to change.
        var cart = await FindAsync(owner, cancellationToken) ?? throw new NotFoundException(ItemNotFound);
        var items = await unitOfWork.Carts.GetItemsAsync(cart.Id, cancellationToken);
        var item = items.FirstOrDefault(i => i.Id == itemId) ?? throw new NotFoundException(ItemNotFound);
        return (cart, item);
    }

    private void Touch(Cart cart, bool isNew)
    {
        cart.LastActivityAt = DateTime.UtcNow;
        if (isNew) return; // already added
        cart.UpdatedAt = cart.LastActivityAt;
        unitOfWork.Carts.Update(cart);
    }

    private async Task<CartDto> BuildDtoAsync(Guid cartId, CancellationToken cancellationToken)
    {
        var items = await unitOfWork.Carts.GetItemsWithDetailsAsync(cartId, cancellationToken);
        return items.ToCartDto(urls);
    }
}
