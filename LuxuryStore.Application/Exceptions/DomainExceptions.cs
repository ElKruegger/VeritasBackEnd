namespace LuxuryStore.Application.Exceptions;

/// <summary>
/// Thrown when a requested entity does not exist. The API's global
/// exception handler (see LuxuryStore-Backend/Middleware/GlobalExceptionHandler.cs)
/// maps this to a 404 response, so services can just throw instead of every
/// controller action having to check for null and return NotFound() itself.
/// </summary>
public class NotFoundException(string message) : Exception(message);

/// <summary>
/// Thrown for a business-rule violation such as a duplicate slug. Mapped to
/// a 409 response by the API's global exception handler.
/// </summary>
public class ConflictException(string message) : Exception(message);

/// <summary>
/// Thrown for a failed authentication attempt (bad credentials, invalid or
/// expired refresh token) or a deactivated account. Mapped to a 401
/// response by the API's global exception handler. Deliberately generic
/// messages at the call site (AuthService) — "invalid email or password",
/// never "no account with that email" — so this never becomes a way to
/// enumerate which emails are registered.
/// </summary>
public class UnauthorizedException(string message) : Exception(message);

/// <summary>Signed in, but not allowed to do this yet (403), e.g. checking out before confirming the email.</summary>
public class ForbiddenException(string message) : Exception(message);

/// <summary>A request that can't be honoured as sent (400), e.g. an invalid or expired email link.</summary>
public class BadRequestException(string message) : Exception(message);

/// <summary>
/// Thrown when the payment provider can't be reached or isn't configured.
/// Mapped to a 503 response: the request was fine, try again later.
/// </summary>
public class PaymentUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Thrown when a webhook's signature doesn't match: it wasn't sent by the
/// payment provider (or was altered). Mapped to a 400 response.
/// </summary>
public class InvalidWebhookException(string message, Exception? inner = null) : Exception(message, inner);
