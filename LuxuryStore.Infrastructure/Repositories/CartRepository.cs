using LuxuryStore.Application.Interfaces;
using LuxuryStore.Domain.Entities;
using LuxuryStore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LuxuryStore.Infrastructure.Repositories;

public class CartRepository(AppDbContext context) : GenericRepository<Cart>(context), ICartRepository
{
    private DbSet<CartItem> Items => Context.Set<CartItem>();

    // No Include(Items): CartService passes the cart to Update() to record
    // activity, and loaded lines would be marked Modified along with it.
    public async Task<Cart?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
        await DbSet.AsNoTracking().FirstOrDefaultAsync(c => c.UserId == userId, cancellationToken);

    public async Task<Cart?> GetByGuestTokenHashAsync(string guestTokenHash, CancellationToken cancellationToken = default) =>
        await DbSet.AsNoTracking().FirstOrDefaultAsync(c => c.GuestTokenHash == guestTokenHash, cancellationToken);

    public async Task<IReadOnlyList<CartItem>> GetItemsAsync(Guid cartId, CancellationToken cancellationToken = default) =>
        await Items.AsNoTracking()
            .Where(i => i.CartId == cartId)
            .OrderBy(i => i.CreatedAt)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<CartItem>> GetItemsWithDetailsAsync(Guid cartId, CancellationToken cancellationToken = default) =>
        await Items.AsNoTracking()
            .Where(i => i.CartId == cartId)
            .Include(i => i.ProductVariant)
                .ThenInclude(v => v.Product)
                    .ThenInclude(p => p.Brand)
            .Include(i => i.ProductVariant)
                .ThenInclude(v => v.Product)
                    .ThenInclude(p => p.Images)
            .AsSplitQuery()
            .OrderBy(i => i.CreatedAt)
            .ToListAsync(cancellationToken);

    public void AddItem(CartItem item) => Items.Add(item);

    public void UpdateItem(CartItem item) => Items.Update(item);

    public void RemoveItem(CartItem item) => Items.Remove(item);

    public async Task<int> DeleteIdleGuestCartsAsync(DateTime cutoff, CancellationToken cancellationToken = default) =>
        await DbSet
            .Where(c => c.UserId == null && c.LastActivityAt < cutoff)
            .ExecuteDeleteAsync(cancellationToken);

    public async Task<int> RemoveVariantsFromUserCartAsync(Guid userId, IReadOnlyCollection<Guid> variantIds, CancellationToken cancellationToken = default) =>
        await Items
            .Where(i => i.Cart.UserId == userId && variantIds.Contains(i.ProductVariantId))
            .ExecuteDeleteAsync(cancellationToken);
}
