using LuxuryStore.Application.Interfaces;
using LuxuryStore.Domain.Entities;
using LuxuryStore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LuxuryStore.Infrastructure.Repositories;

public class AddressRepository(AppDbContext context) : GenericRepository<Address>(context), IAddressRepository
{
    public async Task<IReadOnlyList<Address>> GetForUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
        await DbSet.AsNoTracking()
            .Where(a => a.UserId == userId)
            .OrderByDescending(a => a.IsDefault)
            .ThenBy(a => a.CreatedAt)
            .ToListAsync(cancellationToken);

    public async Task<Address?> GetForUserAsync(Guid userId, Guid addressId, CancellationToken cancellationToken = default) =>
        await DbSet.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == addressId && a.UserId == userId, cancellationToken);
}
