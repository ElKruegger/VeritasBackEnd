using System.IdentityModel.Tokens.Jwt;
using LuxuryStore.Application.DTOs;
using LuxuryStore.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LuxuryStore_Backend.Controllers;

/// <summary>
/// The shopping bag, for guests and signed-in customers alike: no
/// [Authorize]. A signed-in request uses the account's bag; any other uses
/// the guest bag named by the cart cookie, created on the first add.
/// Every change answers with the whole bag, recomputed by the API.
/// </summary>
[ApiController]
[Route("api/v1/cart")]
public class CartController(ICartService cartService) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<CartDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<CartDto>> Get(CancellationToken cancellationToken) =>
        Ok(await cartService.GetAsync(Owner(), cancellationToken));

    /// <summary>
    /// Adds a size of a product, or raises its quantity if it's already in
    /// the bag. Rate-limited: it is the call that creates guest bags.
    /// </summary>
    [HttpPost("items")]
    [EnableRateLimiting("cart")]
    [ProducesResponseType<CartDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<CartDto>> AddItem(AddCartItemDto dto, CancellationToken cancellationToken)
    {
        var owner = Owner();
        var change = await cartService.AddItemAsync(owner, dto, cancellationToken);
        RenewGuestCookie(owner, change.NewGuestToken);
        return Ok(change.Cart);
    }

    [HttpPut("items/{itemId:guid}")]
    [ProducesResponseType<CartDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<CartDto>> UpdateItem(Guid itemId, UpdateCartItemDto dto, CancellationToken cancellationToken)
    {
        var owner = Owner();
        var cart = await cartService.UpdateItemAsync(owner, itemId, dto, cancellationToken);
        RenewGuestCookie(owner, newToken: null);
        return Ok(cart);
    }

    [HttpDelete("items/{itemId:guid}")]
    [ProducesResponseType<CartDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CartDto>> RemoveItem(Guid itemId, CancellationToken cancellationToken)
    {
        var owner = Owner();
        var cart = await cartService.RemoveItemAsync(owner, itemId, cancellationToken);
        RenewGuestCookie(owner, newToken: null);
        return Ok(cart);
    }

    // The access token is validated on every request (the default scheme),
    // also here without [Authorize], so a valid one means a signed-in user.
    private CartOwner Owner() =>
        Guid.TryParse(User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var userId)
            ? CartOwner.ForUser(userId)
            : CartOwner.ForGuest(CartCookies.Read(Request));

    /// <summary>
    /// A guest's cookie lives as long as their bag stays in use: a new bag
    /// sets it, any other change pushes its expiry back.
    /// </summary>
    private void RenewGuestCookie(CartOwner owner, string? newToken)
    {
        if (owner.UserId is not null) return;
        if ((newToken ?? owner.GuestToken) is { } token)
            CartCookies.Write(Response, token);
    }
}
