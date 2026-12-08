using LuxuryStore.Domain.Common;
using LuxuryStore.Domain.Enums;

namespace LuxuryStore.Domain.Entities;

/// <summary>
/// A registered customer (brief section 8). PasswordHash is never the raw
/// password — it's produced by ASP.NET Core Identity's PasswordHasher
/// (see LuxuryStore.Application/DependencyInjection.cs), which already
/// salts and uses PBKDF2 internally, so no separate salt column is needed.
/// </summary>
public class User : BaseEntity
{
    public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;

    // Every self-registered account is a Customer; see UserRole for how an
    // account becomes Admin. Issued as the "role" claim of the access token.
    public UserRole Role { get; set; } = UserRole.Customer;

    // Account lockout (see AuthService.LoginAsync): consecutive wrong
    // passwords since the last successful login, and until when sign-in is
    // refused after too many of them. Null = not locked.
    public int FailedLoginCount { get; set; }
    public DateTime? LockoutEndsAt { get; set; }

    public bool IsLockedOut(DateTime utcNow) => LockoutEndsAt is not null && LockoutEndsAt > utcNow;

    // Email confirmation (see AuthService): when the customer proved the
    // address is theirs by opening the link we sent; null until then, and
    // checkout is refused meanwhile. Only a SHA-256 hash of the link's token
    // is stored, like refresh tokens. Sending a new link replaces it, so an
    // older link stops working.
    public DateTime? EmailConfirmedAt { get; set; }
    public string? EmailConfirmationTokenHash { get; set; }
    public DateTime? EmailConfirmationTokenExpiresAt { get; set; }

    public ICollection<Address> Addresses { get; set; } = new List<Address>();
    public ICollection<RefreshToken> RefreshTokens { get; set; } = new List<RefreshToken>();
}
