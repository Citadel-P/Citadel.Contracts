
namespace Hosting.Common.Attributes;

[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
public class RequirePermissionAttribute(ResourceType resourceType, ResourceAction action) : Attribute
{
    public ResourceType ResourceType { get; } = resourceType;
    public ResourceAction Action { get; } = action;
}