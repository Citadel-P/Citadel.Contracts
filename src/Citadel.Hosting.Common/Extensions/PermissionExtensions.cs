using System.Security.Claims;
using System.IdentityModel.Tokens.Jwt;

namespace Hosting.Common.Extensions;

public static class PermissionExtensions
{
    public static bool IsAdmin(this ClaimsPrincipal user)
    {
        foreach (var role in user.Claims)
        {
            if (role.Type == ClaimTypes.Role && string.Equals(role.Value, "admin", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static bool HasPermission(this ClaimsPrincipal user, string permission)
    {
        foreach (var claim in user.Claims)
        {
            if (string.Equals(claim.Type, "permissions", StringComparison.OrdinalIgnoreCase)
                && claim.Value.IndexOf(permission, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
        }
        return false;
    }

    public static Guid GetActorId(this ClaimsPrincipal user)
    {
        var actorIdClaim = user.FindFirst("actorId") 
            ?? throw new ArgumentNullException("ActorId claim is missing");
        
        return Guid.Parse(actorIdClaim.Value);
    }

    public static Guid GetUserId(this ClaimsPrincipal user)
    {
        var userIdClaim = user.FindFirst(JwtRegisteredClaimNames.Sub)
            ?? user.FindFirst(ClaimTypes.NameIdentifier)
            ?? throw new ArgumentNullException("UserId claim is missing");

        return Guid.Parse(userIdClaim.Value);
    }
}
