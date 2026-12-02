using LuxuryStore.Application.Common;
using LuxuryStore.Application.DTOs;
using LuxuryStore.Application.Interfaces;
using LuxuryStore_Backend.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LuxuryStore_Backend.Controllers;

/// <summary>The signed-in customer's orders.</summary>
[ApiController]
[Authorize]
[Route("api/v1/orders")]
public class OrdersController(IOrderService orderService) : ControllerBase
{
    /// <summary>Placed (paid) orders, newest first.</summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<OrderSummaryDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResult<OrderSummaryDto>>> GetPlaced(
        [FromQuery] OrderQueryParams query, CancellationToken cancellationToken) =>
        Ok(await orderService.GetPlacedAsync(User.UserId(), query, cancellationToken));

    /// <summary>
    /// One order in any state: the confirmation page reads it until the
    /// payment is confirmed (pendingPayment → paid).
    /// </summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<OrderDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OrderDto>> Get(Guid id, CancellationToken cancellationToken) =>
        Ok(await orderService.GetAsync(User.UserId(), id, cancellationToken));
}
