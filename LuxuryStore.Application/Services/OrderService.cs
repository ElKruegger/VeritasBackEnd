using LuxuryStore.Application.Common;
using LuxuryStore.Application.DTOs;
using LuxuryStore.Application.Exceptions;
using LuxuryStore.Application.Interfaces;
using LuxuryStore.Application.Mapping;

namespace LuxuryStore.Application.Services;

/// <summary>
/// A customer's orders, read-only. The history lists placed (paid) orders
/// only: an abandoned payment page is not an order the customer made. A
/// single order can be read in any state, which is how the confirmation
/// page follows a payment until the provider confirms it.
/// </summary>
public class OrderService(IUnitOfWork unitOfWork, IImageUrlResolver urls) : IOrderService
{
    public async Task<PagedResult<OrderSummaryDto>> GetPlacedAsync(Guid userId, OrderQueryParams query, CancellationToken cancellationToken = default)
    {
        var (orders, total) = await unitOfWork.Orders.GetPlacedPagedAsync(userId, query.PageNumber, query.PageSize, cancellationToken);
        return new PagedResult<OrderSummaryDto>
        {
            Items = orders.Select(o => o.ToSummaryDto(urls)).ToList(),
            PageNumber = query.PageNumber,
            PageSize = query.PageSize,
            TotalCount = total
        };
    }

    public async Task<OrderDto> GetAsync(Guid userId, Guid orderId, CancellationToken cancellationToken = default)
    {
        // Scoped to the user: someone else's order id is "not found".
        var order = await unitOfWork.Orders.GetForUserAsync(userId, orderId, cancellationToken)
            ?? throw new NotFoundException("We couldn't find this order.");
        return order.ToDto(urls);
    }
}
