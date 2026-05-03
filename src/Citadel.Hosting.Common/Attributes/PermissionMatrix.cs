namespace Hosting.Common.Attributes;

/// <summary>
/// Single source of truth for all valid (ResourceType, ResourceAction) combinations.
/// Any permission not listed here is considered invalid and will be rejected at attribute
/// construction, runtime enforcement, API input validation, and seeding.
/// </summary>
public static class PermissionMatrix
{
    private static readonly IReadOnlyDictionary<ResourceType, IReadOnlySet<ResourceAction>> _map =
        new Dictionary<ResourceType, IReadOnlySet<ResourceAction>>
        {
            [ResourceType.User] = new HashSet<ResourceAction>
            {
                ResourceAction.View,
                ResourceAction.Create,
                ResourceAction.Update,
                ResourceAction.Delete,
            },

            [ResourceType.Team] = new HashSet<ResourceAction>
            {
                ResourceAction.View,
                ResourceAction.Create,
                ResourceAction.Update,
                ResourceAction.Delete,
            },

            [ResourceType.Role] = new HashSet<ResourceAction>
            {
                ResourceAction.View,
                ResourceAction.Create,
                ResourceAction.Update,
                ResourceAction.Delete,
            },

            [ResourceType.Platform] = new HashSet<ResourceAction>
            {
                ResourceAction.View,
                ResourceAction.Create,
                ResourceAction.Update,
                ResourceAction.Delete,
                ResourceAction.Pull,
                ResourceAction.Exec,
                ResourceAction.Log,
            },

            [ResourceType.Deployment] = new HashSet<ResourceAction>
            {
                ResourceAction.View,
                ResourceAction.Create,
                ResourceAction.Update,
                ResourceAction.Delete,
                ResourceAction.Apply,
                ResourceAction.Log,
                ResourceAction.Exec,
            },

            [ResourceType.Stack] = new HashSet<ResourceAction>
            {
                ResourceAction.View,
                ResourceAction.Create,
                ResourceAction.Update,
                ResourceAction.Delete,
                ResourceAction.Apply,
                ResourceAction.Log,
            },

            [ResourceType.GitRepository] = new HashSet<ResourceAction>
            {
                ResourceAction.View,
                ResourceAction.Create,
                ResourceAction.Update,
                ResourceAction.Delete,
            },

            [ResourceType.GitAccount] = new HashSet<ResourceAction>
            {
                ResourceAction.View,
                ResourceAction.Create,
                ResourceAction.Update,
                ResourceAction.Delete,
            },

            [ResourceType.Registry] = new HashSet<ResourceAction>
            {
                ResourceAction.View,
                ResourceAction.Create,
                ResourceAction.Update,
                ResourceAction.Delete,
            },

            [ResourceType.Alert] = new HashSet<ResourceAction>
            {
                ResourceAction.View,
                ResourceAction.Create,
                ResourceAction.Update,
                ResourceAction.Delete,
            },

            [ResourceType.AlertChannel] = new HashSet<ResourceAction>
            {
                ResourceAction.View,
                ResourceAction.Create,
                ResourceAction.Update,
                ResourceAction.Delete,
            },
        };

    /// <summary>Returns true if the given (resource, action) pair is a valid permission.</summary>
    public static bool IsAllowed(ResourceType resource, ResourceAction action)
        => _map.TryGetValue(resource, out var actions) && actions.Contains(action);

    /// <summary>Returns the full matrix of valid combinations.</summary>
    public static IReadOnlyDictionary<ResourceType, IReadOnlySet<ResourceAction>> GetAll()
        => _map;
}
