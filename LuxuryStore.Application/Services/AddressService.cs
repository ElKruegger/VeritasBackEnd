using LuxuryStore.Application.Common;
using LuxuryStore.Application.DTOs;
using LuxuryStore.Application.Exceptions;
using LuxuryStore.Application.Interfaces;
using LuxuryStore.Application.Mapping;
using LuxuryStore.Domain.Entities;

namespace LuxuryStore.Application.Services;

/// <summary>
/// A customer's address book. Every lookup is scoped to the user: an
/// address id from someone else's book is "not found", never theirs to see
/// or change. Exactly one address is the default whenever there is any.
/// </summary>
public class AddressService(IUnitOfWork unitOfWork) : IAddressService
{
    private const string NotFound = "This address is not in your address book.";

    public async Task<IReadOnlyList<AddressDto>> GetAllAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var addresses = await unitOfWork.Addresses.GetForUserAsync(userId, cancellationToken);
        return addresses.Select(a => a.ToDto()).ToList();
    }

    public async Task<AddressDto> CreateAsync(Guid userId, SaveAddressDto dto, CancellationToken cancellationToken = default)
    {
        var existing = await unitOfWork.Addresses.GetForUserAsync(userId, cancellationToken);
        if (existing.Count >= CheckoutRules.MaxAddressesPerUser)
            throw new ConflictException(
                $"You can keep up to {CheckoutRules.MaxAddressesPerUser} addresses. Remove one to add another.");

        var address = new Address { UserId = userId };
        address.Apply(dto);
        // The first address is the default, whatever was asked.
        address.IsDefault = dto.IsDefault || existing.Count == 0;
        if (address.IsDefault)
            ClearDefault(existing, except: null);

        await unitOfWork.Addresses.AddAsync(address, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return address.ToDto();
    }

    public async Task<AddressDto> UpdateAsync(Guid userId, Guid addressId, SaveAddressDto dto, CancellationToken cancellationToken = default)
    {
        var addresses = await unitOfWork.Addresses.GetForUserAsync(userId, cancellationToken);
        var address = addresses.FirstOrDefault(a => a.Id == addressId) ?? throw new NotFoundException(NotFound);

        address.Apply(dto);
        // Asking for the default makes it so. Unticking it is ignored: there
        // must be a default, and it moves only when another address takes it.
        if (dto.IsDefault && !address.IsDefault)
        {
            address.IsDefault = true;
            ClearDefault(addresses, except: address.Id);
        }

        address.UpdatedAt = DateTime.UtcNow;
        unitOfWork.Addresses.Update(address);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return address.ToDto();
    }

    public async Task DeleteAsync(Guid userId, Guid addressId, CancellationToken cancellationToken = default)
    {
        var addresses = await unitOfWork.Addresses.GetForUserAsync(userId, cancellationToken);
        var address = addresses.FirstOrDefault(a => a.Id == addressId) ?? throw new NotFoundException(NotFound);

        unitOfWork.Addresses.Remove(address);

        // The default went away: the oldest remaining address takes over.
        if (address.IsDefault &&
            addresses.Where(a => a.Id != address.Id).OrderBy(a => a.CreatedAt).FirstOrDefault() is { } next)
        {
            next.IsDefault = true;
            next.UpdatedAt = DateTime.UtcNow;
            unitOfWork.Addresses.Update(next);
        }

        // Orders keep their own copy of the address, so nothing else changes.
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private void ClearDefault(IEnumerable<Address> addresses, Guid? except)
    {
        foreach (var other in addresses.Where(a => a.IsDefault && a.Id != except))
        {
            other.IsDefault = false;
            other.UpdatedAt = DateTime.UtcNow;
            unitOfWork.Addresses.Update(other);
        }
    }
}
