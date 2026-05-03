namespace Hosting.Common.Attributes;

[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
public class RequirePermissionAttribute : Attribute
{
    public ResourceType ResourceType { get; }
    public ResourceAction Action { get; }

    public RequirePermissionAttribute(ResourceType resourceType, ResourceAction action)
    {
        if (!PermissionMatrix.IsAllowed(resourceType, action))
            throw new InvalidOperationException(
                $"Invalid permission defined on handler: [{resourceType}]-[{action}] is not an allowed combination.");

        ResourceType = resourceType;
        Action = action;
    }
}