namespace Hosting.Common.Attributes;

[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
public class RequirePermissionAttribute : Attribute
{
    public ResourceType ResourceType { get; }
    public PermissionLevel PermissionLevel { get; }
    public SpecificPermission SpecificPermission { get; }
    public string? ResourceIdProperty { get; set; }

    public RequirePermissionAttribute(ResourceType resourceType, PermissionLevel permissionLevel)
        : this(resourceType, permissionLevel, SpecificPermission.None)
    {
    }

    public RequirePermissionAttribute(ResourceType resourceType, PermissionLevel permissionLevel, SpecificPermission specificPermission)
    {
        if (!PermissionMatrix.IsAllowed(resourceType, permissionLevel, specificPermission == SpecificPermission.None ? null : [specificPermission]))
            throw new InvalidOperationException(
                $"Invalid permission defined on handler: [{resourceType}]-[{permissionLevel}] with specific [{specificPermission}] is not an allowed combination.");

        ResourceType = resourceType;
        PermissionLevel = permissionLevel;
        SpecificPermission = specificPermission;
    }
}
