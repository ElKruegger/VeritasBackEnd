using LuxuryStore.Application.Interfaces;
using LuxuryStore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Storage;

namespace LuxuryStore.Infrastructure.Repositories;

/// <summary>
/// Lazily creates each repository on first access, all sharing the same
/// AppDbContext instance passed in here — which is what makes
/// SaveChangesAsync() commit everything staged across Brands/Categories/
/// Products/Users/RefreshTokens in one transaction. AppDbContext is itself
/// DI-managed (Scoped), so Dispose() here is a safety net, not the primary
/// owner of its lifetime.
/// </summary>
public class UnitOfWork(AppDbContext context) : IUnitOfWork
{
    private IBrandRepository? _brands;
    private ICategoryRepository? _categories;
    private IProductRepository? _products;
    private IUserRepository? _users;
    private IRefreshTokenRepository? _refreshTokens;
    private ICartRepository? _carts;
    private IAddressRepository? _addresses;
    private IOrderRepository? _orders;

    public IBrandRepository Brands => _brands ??= new BrandRepository(context);
    public ICategoryRepository Categories => _categories ??= new CategoryRepository(context);
    public IProductRepository Products => _products ??= new ProductRepository(context);
    public IUserRepository Users => _users ??= new UserRepository(context);
    public IRefreshTokenRepository RefreshTokens => _refreshTokens ??= new RefreshTokenRepository(context);
    public ICartRepository Carts => _carts ??= new CartRepository(context);
    public IAddressRepository Addresses => _addresses ??= new AddressRepository(context);
    public IOrderRepository Orders => _orders ??= new OrderRepository(context);

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
        context.SaveChangesAsync(cancellationToken);

    // Covers both SaveChangesAsync and the repositories' immediate
    // statements (ExecuteUpdate/ExecuteDelete), which run on the same
    // connection and so join the open transaction.
    public async Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default) =>
        new Transaction(await context.Database.BeginTransactionAsync(cancellationToken));

    private sealed class Transaction(IDbContextTransaction inner) : IUnitOfWorkTransaction
    {
        public Task CommitAsync(CancellationToken cancellationToken = default) => inner.CommitAsync(cancellationToken);

        // Disposing an uncommitted transaction rolls it back.
        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }

    public void Dispose() => context.Dispose();
}
