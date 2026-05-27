using System.Security.Claims;
using System.IdentityModel.Tokens.Jwt;

namespace Hosting.Common.Extensions;

public static class PermissionExtensions
{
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
