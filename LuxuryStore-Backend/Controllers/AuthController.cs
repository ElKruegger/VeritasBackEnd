using LuxuryStore.Application.DTOs;
using LuxuryStore.Application.Interfaces;
using LuxuryStore_Backend.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LuxuryStore_Backend.Controllers;

/// <summary>
/// Minimal endpoint set for brief 7.2: register, login, refresh, logout,
/// and "who am I" for the frontend to check session state on load.
///
/// AccessToken/RefreshToken never appear in a JSON response body — they're
/// written straight into httpOnly, Secure cookies (never localStorage, per
/// the brief; see AuthCookies) and the client never touches their raw
/// values. Register/Login/Refresh are rate-limited (brief section 9) since
/// they're exactly the endpoints an unauthenticated attacker would hammer.
/// </summary>
[ApiController]
[Route("api/v1/auth")]
public class AuthController(
    IAuthService authService,
    ICartService cartService,
    ILogger<AuthController> logger) : ControllerBase
{
    [HttpPost("register")]
    [EnableRateLimiting("auth")]
    [ProducesResponseType<UserDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<UserDto>> Register(RegisterDto dto, CancellationToken cancellationToken)
    {
        var result = await authService.RegisterAsync(dto, cancellationToken);
        await AdoptGuestCartAsync(result.User.Id, cancellationToken);
        AuthCookies.Write(Response, result);
        return CreatedAtAction(nameof(Me), null, result.User);
    }

    [HttpPost("login")]
    [EnableRateLimiting("auth")]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<UserDto>> Login(LoginDto dto, CancellationToken cancellationToken)
    {
        var result = await authService.LoginAsync(dto, cancellationToken);
        await AdoptGuestCartAsync(result.User.Id, cancellationToken);
        AuthCookies.Write(Response, result);
        return Ok(result.User);
    }

    [HttpPost("refresh")]
    [EnableRateLimiting("auth")]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<UserDto>> Refresh(CancellationToken cancellationToken)
    {
        if (!Request.Cookies.TryGetValue(AuthCookies.RefreshToken, out var refreshToken) || string.IsNullOrEmpty(refreshToken))
            return Unauthorized();

        var result = await authService.RefreshAsync(refreshToken, cancellationToken);
        await AdoptGuestCartAsync(result.User.Id, cancellationToken);
        AuthCookies.Write(Response, result);
        return Ok(result.User);
    }

    /// <summary>
    /// Deliberately NOT [Authorize]: the access token lives only 15 minutes,
    /// so requiring it meant a user returning after a break could not log
    /// out — the call 401'd and both cookies (plus a still-valid refresh
    /// token on the server) survived. Logout only needs the refresh-token
    /// cookie, is idempotent, and revoking your own session can't harm anyone.
    /// </summary>
    [HttpPost("logout")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        if (Request.Cookies.TryGetValue(AuthCookies.RefreshToken, out var refreshToken) && !string.IsNullOrEmpty(refreshToken))
            await authService.LogoutAsync(refreshToken, cancellationToken);

        AuthCookies.Clear(Response);
        return NoContent();
    }

    [HttpGet("me")]
    [Authorize]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<UserDto>> Me(CancellationToken cancellationToken) =>
        // Read from the database, not from the access token's claims: those
        // were written up to 15 minutes ago, and "is the email confirmed?"
        // must change the moment the customer opens the link.
        Ok(await authService.GetCurrentUserAsync(User.UserId(), cancellationToken));

    /// <summary>
    /// Opens an email-confirmation link. Public: the link may be opened in
    /// another browser (or on the phone) than the one that is signed in;
    /// the token itself proves the inbox. Rate-limited like sign-in, so
    /// tokens can't be guessed at speed (they are 256-bit anyway).
    /// </summary>
    [HttpPost("confirm-email")]
    [EnableRateLimiting("auth")]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<UserDto>> ConfirmEmail(ConfirmEmailDto dto, CancellationToken cancellationToken) =>
        Ok(await authService.ConfirmEmailAsync(dto.Token, cancellationToken));

    /// <summary>Sends a new confirmation link to the signed-in customer. Rate-limited: each call sends an email.</summary>
    [HttpPost("resend-confirmation")]
    [Authorize]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> ResendConfirmation(CancellationToken cancellationToken)
    {
        await authService.ResendEmailConfirmationAsync(User.UserId(), cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// Moves the visitor's guest bag into the account they just signed in to
    /// (on refresh too: a signed-in customer whose access token had expired
    /// shops as a guest until the next refresh). Signing in must never fail
    /// because of the bag, so a failed merge is logged and the guest bag is
    /// simply left behind; it expires on its own.
    /// </summary>
    private async Task AdoptGuestCartAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (CartCookies.Read(Request) is not { } guestToken) return;
        try
        {
            await cartService.MergeGuestCartAsync(userId, guestToken, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not merge the guest bag into the bag of user {UserId}", userId);
        }
        CartCookies.Clear(Response);
    }
}
