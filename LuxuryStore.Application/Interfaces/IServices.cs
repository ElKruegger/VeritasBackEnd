using LuxuryStore.Application.Common;
using LuxuryStore.Application.DTOs;

namespace LuxuryStore.Application.Interfaces;

// These are the abstractions controllers depend on (constructor injection)
// instead of depending on BrandService/CategoryService/ProductService/
// AuthService directly. A controller that only knows "something
// implementing IBrandService" can be unit-tested with a hand-written fake,
// and the real implementation can be swapped without touching the controller.

public interface IBrandService
{
    Task<IReadOnlyList<BrandDto>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<BrandDto> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<BrandDto> CreateAsync(CreateBrandDto dto, CancellationToken cancellationToken = default);
    Task<BrandDto> UpdateAsync(Guid id, UpdateBrandDto dto, CancellationToken cancellationToken = default);
    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}

public interface ICategoryService
{
    Task<IReadOnlyList<CategoryDto>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<CategoryDto> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<CategoryDto> CreateAsync(CreateCategoryDto dto, CancellationToken cancellationToken = default);
    Task<CategoryDto> UpdateAsync(Guid id, UpdateCategoryDto dto, CancellationToken cancellationToken = default);
    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}

public interface IProductService
{
    Task<PagedResult<ProductListItemDto>> GetPagedAsync(ProductQueryParams query, CancellationToken cancellationToken = default);
    Task<ProductFiltersDto> GetFiltersAsync(ProductFilterQuery query, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ProductListItemDto>> GetRelatedAsync(Guid id, RelatedProductsQuery query, CancellationToken cancellationToken = default);
    Task<ProductDto> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<ProductDto> GetBySlugAsync(string slug, CancellationToken cancellationToken = default);
    Task<ProductDto> CreateAsync(CreateProductDto dto, CancellationToken cancellationToken = default);
    Task<ProductDto> UpdateAsync(Guid id, UpdateProductDto dto, CancellationToken cancellationToken = default);
    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);

    Task<ProductVariantDto> AddVariantAsync(Guid productId, CreateProductVariantDto dto, CancellationToken cancellationToken = default);
    Task<ProductVariantDto> UpdateVariantAsync(Guid productId, Guid variantId, UpdateProductVariantDto dto, CancellationToken cancellationToken = default);
    Task RemoveVariantAsync(Guid productId, Guid variantId, CancellationToken cancellationToken = default);

    Task<ProductImageDto> AddImageAsync(Guid productId, CreateProductImageDto dto, CancellationToken cancellationToken = default);
    Task RemoveImageAsync(Guid productId, Guid imageId, CancellationToken cancellationToken = default);
}

/// <summary>Registration, login, refresh-token rotation and logout (brief 7.2).</summary>
public interface IAuthService
{
    Task<AuthResultDto> RegisterAsync(RegisterDto dto, CancellationToken cancellationToken = default);
    Task<AuthResultDto> LoginAsync(LoginDto dto, CancellationToken cancellationToken = default);
    Task<AuthResultDto> RefreshAsync(string refreshToken, CancellationToken cancellationToken = default);
    Task LogoutAsync(string refreshToken, CancellationToken cancellationToken = default);

    /// <summary>The signed-in user as stored now (the access token's claims can be minutes old).</summary>
    Task<UserDto> GetCurrentUserAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>Confirms the address an email-confirmation link was sent to. Idempotent while the link is valid.</summary>
    Task<UserDto> ConfirmEmailAsync(string token, CancellationToken cancellationToken = default);

    /// <summary>Sends a new confirmation link (the previous one stops working); nothing if already confirmed.</summary>
    Task ResendEmailConfirmationAsync(Guid userId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Who a bag belongs to in a request: the signed-in user, or else the guest
/// token from the visitor's cart cookie (null when they have none yet).
/// </summary>
public sealed record CartOwner(Guid? UserId, string? GuestToken)
{
    public static CartOwner ForUser(Guid userId) => new(userId, null);
    public static CartOwner ForGuest(string? guestToken) => new(null, guestToken);
}

/// <summary>
/// The bag after a change, plus the token of a guest bag created by that
/// change: the API must hand it to the visitor in the cart cookie, or the
/// bag could never be found again.
/// </summary>
public sealed record CartChange(CartDto Cart, string? NewGuestToken);

/// <summary>The shopping bag, for guests and signed-in users.</summary>
public interface ICartService
{
    Task<CartDto> GetAsync(CartOwner owner, CancellationToken cancellationToken = default);
    Task<CartChange> AddItemAsync(CartOwner owner, AddCartItemDto dto, CancellationToken cancellationToken = default);
    Task<CartDto> UpdateItemAsync(CartOwner owner, Guid itemId, UpdateCartItemDto dto, CancellationToken cancellationToken = default);
    Task<CartDto> RemoveItemAsync(CartOwner owner, Guid itemId, CancellationToken cancellationToken = default);

    /// <summary>Moves a guest bag into the user's bag (on sign-in) and deletes it.</summary>
    Task MergeGuestCartAsync(Guid userId, string guestToken, CancellationToken cancellationToken = default);
}

/// <summary>A customer's address book.</summary>
public interface IAddressService
{
    Task<IReadOnlyList<AddressDto>> GetAllAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<AddressDto> CreateAsync(Guid userId, SaveAddressDto dto, CancellationToken cancellationToken = default);
    Task<AddressDto> UpdateAsync(Guid userId, Guid addressId, SaveAddressDto dto, CancellationToken cancellationToken = default);
    Task DeleteAsync(Guid userId, Guid addressId, CancellationToken cancellationToken = default);
}

/// <summary>Placing orders and following their payment.</summary>
public interface ICheckoutService
{
    /// <summary>
    /// Turns the customer's bag into an order: checks it, holds the stock,
    /// and opens the payment page. Any earlier unpaid order of theirs is
    /// cancelled first (its stock goes back).
    /// </summary>
    Task<CheckoutStartedDto> StartAsync(Guid userId, StartCheckoutDto dto, CancellationToken cancellationToken = default);

    /// <summary>Applies a verified payment notification (idempotent: repeats are no-ops).</summary>
    Task HandlePaymentEventAsync(PaymentEvent paymentEvent, CancellationToken cancellationToken = default);

    /// <summary>Cancels unpaid orders whose hold ran out and gives their stock back. Returns how many.</summary>
    Task<int> CancelExpiredOrdersAsync(CancellationToken cancellationToken = default);
}

/// <summary>A customer's orders.</summary>
public interface IOrderService
{
    Task<PagedResult<OrderSummaryDto>> GetPlacedAsync(Guid userId, OrderQueryParams query, CancellationToken cancellationToken = default);
    Task<OrderDto> GetAsync(Guid userId, Guid orderId, CancellationToken cancellationToken = default);
}
