namespace Hosting.Common.Attributes;

public static class PermissionHelpers
{
    public static int GetGrantedPermissionMask(PermissionLevel requiredPermissionLevel)
        => requiredPermissionLevel switch
        {
            PermissionLevel.Read => (int)(PermissionLevel.Read | PermissionLevel.Write | PermissionLevel.Execute),
            PermissionLevel.Write => (int)(PermissionLevel.Write | PermissionLevel.Execute),
            PermissionLevel.Execute => (int)PermissionLevel.Execute,
            _ => throw new ArgumentOutOfRangeException(nameof(requiredPermissionLevel), requiredPermissionLevel, null),
        };
}
