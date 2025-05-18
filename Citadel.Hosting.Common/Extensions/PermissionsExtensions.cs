using System.Security.Claims;

namespace Hosting.Common.Extensions;

public static class PermissionsExtensions
{
    public static bool IsAdmin(this ClaimsPrincipal user)
        => user.IsInRole("Admin");

    public static bool HasPermission(this ClaimsPrincipal user, string permission) 
        => user.Claims.Any(c => c.Type == "permissions" && c.Value.Contains(permission));
}
