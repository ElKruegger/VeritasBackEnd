using LuxuryStore.Application.DTOs;
using LuxuryStore.Application.Interfaces;
using LuxuryStore_Backend.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LuxuryStore_Backend.Controllers;

/// <summary>
/// Turns the signed-in customer's bag into an order and answers with the
/// payment page to send them to. Guests sign in first (their bag comes with
/// them). Rate-limited per user: every call holds stock and opens a page
/// at the payment provider.
/// </summary>
[ApiController]
[Authorize]
[Route("api/v1/checkout")]
public class CheckoutController(ICheckoutService checkoutService) : ControllerBase
{
    [HttpPost]
    [EnableRateLimiting("checkout")]
    [ProducesResponseType<CheckoutStartedDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<CheckoutStartedDto>> Start(StartCheckoutDto dto, CancellationToken cancellationToken) =>
        Ok(await checkoutService.StartAsync(User.UserId(), dto, cancellationToken));
}
