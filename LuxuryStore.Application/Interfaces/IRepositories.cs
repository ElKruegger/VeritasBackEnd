using LuxuryStore.Application.DTOs;
using LuxuryStore.Domain.Common;
using LuxuryStore.Domain.Entities;

namespace LuxuryStore.Application.Interfaces;

/// <summary>
/// Basic CRUD surface shared by every aggregate. Entity-specific
/// repositories extend this with the queries that need custom
/// Include()/filtering logic — see IProductRepository — instead of leaking
/// IQueryable out of the repository, which would defeat the point of the
/// abstraction (Infrastructure/EF Core details would leak into Application).
/// </summary>
public interface IGenericRepository<T> where T : BaseEntity
{
    Task<T?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<T>> GetAllAsync(CancellationToken cancellationToken = default);
    Task AddAsync(T entity, CancellationToken cancellationToken = default);
    void Update(T entity);
    void Remove(T entity);
}

public interface IBrandRepository : IGenericRepository<Brand>
{
    Task<bool> SlugExistsAsync(string slug, Guid? excludeId = null, CancellationToken cancellationToken = default);
}

public interface ICategoryRepository : IGenericRepository<Category>
{
    Task<bool> SlugExistsAsync(string slug, Guid? excludeId = null, CancellationToken cancellationToken = default);
}

public interface IProductRepository : IGenericRepository<Product>
{
    Task<Product?> GetByIdWithDetailsAsync(Guid id, CancellationToken cancellationToken = default);
    Task<Product?> GetBySlugWithDetailsAsync(string slug, CancellationToken cancellationToken = default);
    Task<(IReadOnlyList<Product> Items, int TotalCount)> GetPagedAsync(ProductQueryParams query, CancellationToken cancellationToken = default);
    Task<bool> SlugExistsAsync(string slug, Guid? excludeId = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Raw filter values of a catalog slice (active products only). Sizes
    /// come back unsorted — ordering them for display is ProductService's job.
    /// </summary>
    Task<ProductFacets> GetFacetsAsync(ProductFilterQuery query, CancellationToken cancellationToken = default);

    /// <summary>
    /// Active products of the same category, excluding the product itself:
    /// same brand first, then newest. Loaded like GetPagedAsync items.
    /// </summary>
    Task<IReadOnlyList<Product>> GetRelatedAsync(Product product, int limit, CancellationToken cancellationToken = default);

    // Variants aren't their own aggregate (nothing ever queries a variant
    // outside the context of a product), so they're reached through the
    // product repository rather than getting an IProductVariantRepository.
    Task<ProductVariant?> GetVariantAsync(Guid productId, Guid variantId, CancellationToken cancellationToken = default);
    /// <summary>A variant by its own id, with its product loaded (to check both are buyable).</summary>
    Task<ProductVariant?> GetVariantWithProductAsync(Guid variantId, CancellationToken cancellationToken = default);
    void AddVariant(ProductVariant variant);
    void UpdateVariant(ProductVariant variant);

    /// <summary>
    /// Holds <paramref name="quantity"/> of a variant for an order: one
    /// conditional UPDATE ("lower the stock only if at least that many are
    /// left and the piece is still on sale"), so two checkouts can never both
    /// take the last piece. Runs immediately (inside the caller's
    /// transaction). False when there isn't enough.
    /// </summary>
    Task<bool> TryTakeStockAsync(Guid variantId, int quantity, CancellationToken cancellationToken = default);

    /// <summary>Gives stock held by a cancelled order back. Runs immediately.</summary>
    Task ReturnStockAsync(Guid variantId, int quantity, CancellationToken cancellationToken = default);
    void RemoveVariant(ProductVariant variant);

    // Images, same reasoning as variants: always reached through their product.
    Task<ProductImage?> GetImageAsync(Guid productId, Guid imageId, CancellationToken cancellationToken = default);
    Task<int?> GetMaxImageSortOrderAsync(Guid productId, CancellationToken cancellationToken = default);
    void AddImage(ProductImage image);
    void RemoveImage(ProductImage image);
}

/// <summary>Result of IProductRepository.GetFacetsAsync.</summary>
public sealed record ProductFacets(
    IReadOnlyList<Brand> Brands,
    IReadOnlyList<string> Sizes,
    decimal? MinPrice,
    decimal? MaxPrice);

public interface IUserRepository : IGenericRepository<User>
{
    Task<User?> GetByEmailAsync(string email, CancellationToken cancellationToken = default);
    Task<bool> EmailExistsAsync(string email, Guid? excludeId = null, CancellationToken cancellationToken = default);

    /// <summary>The user an email-confirmation link was sent to, by the hash of its token; tracked, to be confirmed.</summary>
    Task<User?> GetByEmailConfirmationTokenHashAsync(string tokenHash, CancellationToken cancellationToken = default);
}

public interface IRefreshTokenRepository : IGenericRepository<RefreshToken>
{
    Task<RefreshToken?> GetByTokenHashAsync(string tokenHash, CancellationToken cancellationToken = default);

    /// <summary>
    /// Revokes every still-active refresh token of a user in one UPDATE
    /// statement. Runs immediately (ExecuteUpdate), NOT deferred until
    /// IUnitOfWork.SaveChangesAsync — callers use it right before throwing,
    /// so there is no later SaveChanges that would persist a staged change.
    /// Returns how many tokens were revoked.
    /// </summary>
    Task<int> RevokeAllActiveForUserAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes every refresh token that expired before <paramref name="cutoff"/>,
    /// revoked or not, in one DELETE statement (runs immediately, like
    /// RevokeAllActiveForUserAsync). Returns how many rows were deleted.
    /// </summary>
    Task<int> DeleteExpiredAsync(DateTime cutoff, CancellationToken cancellationToken = default);
}

public interface ICartRepository : IGenericRepository<Cart>
{
    Task<Cart?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<Cart?> GetByGuestTokenHashAsync(string guestTokenHash, CancellationToken cancellationToken = default);

    /// <summary>
    /// The lines only, without navigations: safe to change and pass to
    /// UpdateItem (a loaded graph would be marked Modified as a whole).
    /// </summary>
    Task<IReadOnlyList<CartItem>> GetItemsAsync(Guid cartId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The lines with variant, product, brand and images, oldest first. For
    /// reading only (building the CartDto, checking stock): never Update them.
    /// </summary>
    Task<IReadOnlyList<CartItem>> GetItemsWithDetailsAsync(Guid cartId, CancellationToken cancellationToken = default);

    void AddItem(CartItem item);
    void UpdateItem(CartItem item);
    void RemoveItem(CartItem item);

    /// <summary>
    /// Deletes guest bags untouched since <paramref name="cutoff"/> (their
    /// lines go with them), in one DELETE that runs immediately, like
    /// IRefreshTokenRepository.DeleteExpiredAsync. Returns how many.
    /// </summary>
    Task<int> DeleteIdleGuestCartsAsync(DateTime cutoff, CancellationToken cancellationToken = default);

    /// <summary>
    /// Takes the given pieces out of a user's bag once they are paid for
    /// (anything added since stays). Runs immediately. Returns how many lines.
    /// </summary>
    Task<int> RemoveVariantsFromUserCartAsync(Guid userId, IReadOnlyCollection<Guid> variantIds, CancellationToken cancellationToken = default);
}

public interface IAddressRepository : IGenericRepository<Address>
{
    /// <summary>A user's address book: the default first, then oldest first.</summary>
    Task<IReadOnlyList<Address>> GetForUserAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>One address, only if it belongs to the user.</summary>
    Task<Address?> GetForUserAsync(Guid userId, Guid addressId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Orders. Status changes are conditional single-statement UPDATEs
/// ("PendingPayment → Paid only if it is still PendingPayment") that run
/// immediately and say whether they happened: when the same webhook arrives
/// twice, or a webhook races the cleanup job, exactly one of them wins, so
/// stock is never given back twice and an order is never paid twice.
/// </summary>
public interface IOrderRepository : IGenericRepository<Order>
{
    /// <summary>One order with its lines, only if it belongs to the user.</summary>
    Task<Order?> GetForUserAsync(Guid userId, Guid orderId, CancellationToken cancellationToken = default);

    /// <summary>An order with its lines, whoever it belongs to (webhooks, cleanup).</summary>
    Task<Order?> GetWithItemsAsync(Guid orderId, CancellationToken cancellationToken = default);

    /// <summary>A user's placed (paid) orders with their lines, newest first.</summary>
    Task<(IReadOnlyList<Order> Items, int TotalCount)> GetPlacedPagedAsync(Guid userId, int pageNumber, int pageSize, CancellationToken cancellationToken = default);

    /// <summary>A user's orders still waiting for payment, with their lines.</summary>
    Task<IReadOnlyList<Order>> GetPendingForUserAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>Unpaid orders whose hold ended before <paramref name="cutoff"/>, with their lines.</summary>
    Task<IReadOnlyList<Order>> GetExpiredPendingAsync(DateTime cutoff, int limit, CancellationToken cancellationToken = default);

    /// <summary>Records the payment page of an order. Runs immediately.</summary>
    Task SetPaymentSessionAsync(Guid orderId, string sessionId, CancellationToken cancellationToken = default);

    /// <summary>PendingPayment → Paid. False when the order wasn't pending (already handled).</summary>
    Task<bool> TryMarkPaidAsync(Guid orderId, string? paymentReference, DateTime paidAt, CancellationToken cancellationToken = default);

    /// <summary>PendingPayment → Cancelled. False when the order wasn't pending (already handled).</summary>
    Task<bool> TryCancelAsync(Guid orderId, DateTime cancelledAt, CancellationToken cancellationToken = default);
}

/// <summary>A database transaction opened by IUnitOfWork; rolled back if disposed uncommitted.</summary>
public interface IUnitOfWorkTransaction : IAsyncDisposable
{
    Task CommitAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Coordinates repositories that share one DbContext/transaction. Services
/// call repository methods to stage changes in memory, then call
/// SaveChangesAsync exactly once per request — that's what makes a
/// multi-entity write (e.g. validating a Brand and a Category before
/// inserting a Product) atomic without each repository opening its own
/// transaction, and it's why repositories never call SaveChanges themselves.
/// </summary>
public interface IUnitOfWork : IDisposable
{
    IBrandRepository Brands { get; }
    ICategoryRepository Categories { get; }
    IProductRepository Products { get; }
    IUserRepository Users { get; }
    IRefreshTokenRepository RefreshTokens { get; }
    ICartRepository Carts { get; }
    IAddressRepository Addresses { get; }
    IOrderRepository Orders { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// An explicit transaction, for the few writes that mix immediate
    /// statements (stock, status changes) with SaveChangesAsync and must
    /// succeed or fail together, like placing an order.
    /// </summary>
    Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default);
}
