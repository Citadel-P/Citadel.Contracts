namespace Hosting.Common.Attributes;

public readonly record struct PermissionMetadata(PermissionLevel PermissionLevel, SpecificPermission SpecificPermissions)
{
    public static PermissionMetadata Empty { get; } = new(PermissionLevel.None, SpecificPermission.None);

    public bool Has(
        PermissionLevel requiredPermissionLevel,
        SpecificPermission requiredSpecificPermission = SpecificPermission.None)
    {
        var grantedMask = PermissionHelpers.GetGrantedPermissionMask(requiredPermissionLevel);

        var hasLevel = (PermissionLevel & (PermissionLevel)grantedMask) != 0;

        if (!hasLevel)
            return false;

        return requiredSpecificPermission == SpecificPermission.None
            || (SpecificPermissions & requiredSpecificPermission) == requiredSpecificPermission;
    }
}
