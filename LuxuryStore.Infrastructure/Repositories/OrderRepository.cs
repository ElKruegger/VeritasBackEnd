using LuxuryStore.Application.Interfaces;
using LuxuryStore.Domain.Entities;
using LuxuryStore.Domain.Enums;
using LuxuryStore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LuxuryStore.Infrastructure.Repositories;

public class OrderRepository(AppDbContext context) : GenericRepository<Order>(context), IOrderRepository
{
    private IQueryable<Order> WithItems => DbSet.AsNoTracking().Include(o => o.Items);

    public async Task<Order?> GetForUserAsync(Guid userId, Guid orderId, CancellationToken cancellationToken = default) =>
        await WithItems.FirstOrDefaultAsync(o => o.Id == orderId && o.UserId == userId, cancellationToken);

    public async Task<Order?> GetWithItemsAsync(Guid orderId, CancellationToken cancellationToken = default) =>
        await WithItems.FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);

    public async Task<(IReadOnlyList<Order> Items, int TotalCount)> GetPlacedPagedAsync(
        Guid userId, int pageNumber, int pageSize, CancellationToken cancellationToken = default)
    {
        var placed = DbSet.AsNoTracking().Where(o => o.UserId == userId && o.Status == OrderStatus.Paid);
        var total = await placed.CountAsync(cancellationToken);
        var items = await placed
            .Include(o => o.Items)
            .OrderByDescending(o => o.CreatedAt)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);
        return (items, total);
    }

    public async Task<IReadOnlyList<Order>> GetPendingForUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
        await WithItems
            .Where(o => o.UserId == userId && o.Status == OrderStatus.PendingPayment)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Order>> GetExpiredPendingAsync(DateTime cutoff, int limit, CancellationToken cancellationToken = default) =>
        await WithItems
            .Where(o => o.Status == OrderStatus.PendingPayment && o.ReservedUntil < cutoff)
            .OrderBy(o => o.ReservedUntil)
            .Take(limit)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);

    public async Task SetPaymentSessionAsync(Guid orderId, string sessionId, CancellationToken cancellationToken = default) =>
        await DbSet
            .Where(o => o.Id == orderId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(o => o.PaymentSessionId, sessionId)
                .SetProperty(o => o.UpdatedAt, DateTime.UtcNow), cancellationToken);

    public async Task<bool> TryMarkPaidAsync(Guid orderId, string? paymentReference, DateTime paidAt, CancellationToken cancellationToken = default) =>
        await DbSet
            .Where(o => o.Id == orderId && o.Status == OrderStatus.PendingPayment)
            .ExecuteUpdateAsync(s => s
                .SetProperty(o => o.Status, OrderStatus.Paid)
                .SetProperty(o => o.PaymentReference, paymentReference)
                .SetProperty(o => o.PaidAt, paidAt)
                .SetProperty(o => o.UpdatedAt, paidAt), cancellationToken) == 1;

    public async Task<bool> TryCancelAsync(Guid orderId, DateTime cancelledAt, CancellationToken cancellationToken = default) =>
        await DbSet
            .Where(o => o.Id == orderId && o.Status == OrderStatus.PendingPayment)
            .ExecuteUpdateAsync(s => s
                .SetProperty(o => o.Status, OrderStatus.Cancelled)
                .SetProperty(o => o.CancelledAt, cancelledAt)
                .SetProperty(o => o.UpdatedAt, cancelledAt), cancellationToken) == 1;
}
