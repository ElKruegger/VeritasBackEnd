using LuxuryStore.Domain.Common;

namespace LuxuryStore.Domain.Entities;

/// <summary>
/// A shopping bag. Belongs either to a signed-in user (UserId) or to a
/// visitor (GuestTokenHash: the SHA-256 of a random token kept in the
/// visitor's httpOnly cart cookie), never both; a database check constraint
/// enforces it. A guest bag is merged into the user's bag when they sign in.
///
/// No prices are stored here: a bag always shows today's prices. Prices are
/// frozen by the order at checkout.
/// </summary>
public class Cart : BaseEntity
{
    public Guid? UserId { get; set; }
    public User? User { get; set; }

    public string? GuestTokenHash { get; set; }

    /// <summary>Last change to the bag; guest bags idle for too long are deleted.</summary>
    public DateTime LastActivityAt { get; set; } = DateTime.UtcNow;

    public ICollection<CartItem> Items { get; set; } = new List<CartItem>();
}
