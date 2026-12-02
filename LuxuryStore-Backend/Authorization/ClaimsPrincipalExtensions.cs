using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace LuxuryStore_Backend.Authorization;

public static class ClaimsPrincipalExtensions
{
    /// <summary>
    /// The signed-in user's id (the access token's "sub" claim). Only for
    /// [Authorize] endpoints, where a valid token is guaranteed: a token
    /// without a usable "sub" was not issued by this API.
    /// </summary>
    public static Guid UserId(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var id)
            ? id
            : throw new InvalidOperationException("The access token has no valid 'sub' claim.");
}
