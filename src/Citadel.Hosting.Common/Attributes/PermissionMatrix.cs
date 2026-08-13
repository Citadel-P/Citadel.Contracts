namespace Hosting.Common.Attributes;

/// <summary>
/// Single source of truth for valid permission capabilities per resource type.
/// The registry defines which resources support hierarchical base levels and which
/// specific capabilities are available, including each specific capability's minimum
/// required base level.
/// </summary>
public static class PermissionMatrix
{
    private static readonly Dictionary<ResourceType, PermissionCapabilitySet> _map = new ()
    {
        [ResourceType.User] = PermissionCapabilitySet.Create(),
        [ResourceType.Team] = PermissionCapabilitySet.Create(),
        [ResourceType.Role] = PermissionCapabilitySet.Create(),
        [ResourceType.ServiceAccount] = PermissionCapabilitySet.Create(
            (SpecificPermission.Use, PermissionLevel.Read),
            (SpecificPermission.ManageCredentials, PermissionLevel.Read)),
        [ResourceType.Platform] = PermissionCapabilitySet.Create(
            (SpecificPermission.Logs, PermissionLevel.Read),
            (SpecificPermission.Pull, PermissionLevel.Read),
            (SpecificPermission.Terminal, PermissionLevel.Read),
            (SpecificPermission.Inspect, PermissionLevel.Read),
            (SpecificPermission.ManageNodeAgents, PermissionLevel.Execute)),
        [ResourceType.Deployment] = PermissionCapabilitySet.Create(
            (SpecificPermission.Apply, PermissionLevel.Read),
            (SpecificPermission.ResourceBindings, PermissionLevel.Read),
            (SpecificPermission.Logs, PermissionLevel.Read),
            (SpecificPermission.Terminal, PermissionLevel.Read),
            (SpecificPermission.Inspect, PermissionLevel.Read)),
        [ResourceType.SwarmService] = PermissionCapabilitySet.Create(
            (SpecificPermission.Apply, PermissionLevel.Read),
            (SpecificPermission.ResourceBindings, PermissionLevel.Read),
            (SpecificPermission.Logs, PermissionLevel.Read),
            (SpecificPermission.Inspect, PermissionLevel.Read)),
        [ResourceType.Stack] = PermissionCapabilitySet.Create(
            (SpecificPermission.Apply, PermissionLevel.Read),
            (SpecificPermission.ResourceBindings, PermissionLevel.Read),
            (SpecificPermission.Releases, PermissionLevel.Read),
            (SpecificPermission.Logs, PermissionLevel.Read),
            (SpecificPermission.Inspect, PermissionLevel.Read)),
        [ResourceType.GitRepository] = PermissionCapabilitySet.Create(),
        [ResourceType.GitAccount] = PermissionCapabilitySet.Create(),
        [ResourceType.Binding] = PermissionCapabilitySet.Create(),
        [ResourceType.Tag] = PermissionCapabilitySet.Create(),
        [ResourceType.AutomationAction] = PermissionCapabilitySet.Create(),
        [ResourceType.License] = PermissionCapabilitySet.Create(),
        [ResourceType.BackupRepository] = PermissionCapabilitySet.Create(),
        [ResourceType.BackupPolicy] = PermissionCapabilitySet.Create(
            (SpecificPermission.Restore, PermissionLevel.Read)),
        [ResourceType.Build] = PermissionCapabilitySet.Create(
            (SpecificPermission.Apply, PermissionLevel.Read)),
        [ResourceType.BuildAgentPool] = PermissionCapabilitySet.Create(
            (SpecificPermission.Apply, PermissionLevel.Read)),
        [ResourceType.Volume] = PermissionCapabilitySet.Create(
            (SpecificPermission.Browse, PermissionLevel.Read),
            (SpecificPermission.Download, PermissionLevel.Read)),
        [ResourceType.Registry] = PermissionCapabilitySet.Create(),
        [ResourceType.Alert] = PermissionCapabilitySet.Create(),
        [ResourceType.AlertChannel] = PermissionCapabilitySet.Create(),
     };

    public static bool IsAllowed(
        ResourceType resourceType,
        PermissionLevel level,
        IEnumerable<SpecificPermission>? specificPermissions)
    {
        if (!_map.TryGetValue(resourceType, out var capabilities) || !Enum.IsDefined(level))
            return false;

        if (level > capabilities.MaximumLevel)
            return false;

        if (specificPermissions is null)
            return true;

        foreach (var specificPermission in specificPermissions)
        {
            if (specificPermission == SpecificPermission.None)
                continue;

            if (!capabilities.SpecificPermissionMinimumLevels.TryGetValue(specificPermission, out var minimumLevel))
                return false;

            if (level < minimumLevel)
                return false;
        }

        return true;
    }

    public static IReadOnlyDictionary<ResourceType, PermissionCapabilitySet> GetAll() => _map;

    public sealed class PermissionCapabilitySet(
        PermissionLevel maximumLevel,
        IReadOnlyDictionary<SpecificPermission, PermissionLevel> specificPermissionMinimumLevels)
    {
        public PermissionLevel MaximumLevel { get; } = maximumLevel;
        public IReadOnlyDictionary<SpecificPermission, PermissionLevel> SpecificPermissionMinimumLevels { get; } = specificPermissionMinimumLevels;

        public static PermissionCapabilitySet Create(PermissionLevel maximumLevel, params (SpecificPermission SpecificPermission, PermissionLevel MinimumLevel)[] specifics)
        {
            if (!Enum.IsDefined(maximumLevel))
                throw new InvalidOperationException($"Unsupported maximum permission level [{maximumLevel}].");

            foreach (var (_, minimumLevel) in specifics)
            {
                if (!Enum.IsDefined(minimumLevel))
                    throw new InvalidOperationException($"Unsupported specific permission minimum level [{minimumLevel}].");

                if (minimumLevel > maximumLevel)
                    throw new InvalidOperationException(
                        $"Specific permission minimum level [{minimumLevel}] cannot exceed maximum level [{maximumLevel}].");
            }

            return new(
                maximumLevel,
                specifics.ToDictionary(x => x.SpecificPermission, x => x.MinimumLevel));
        }

        public static PermissionCapabilitySet Create(params (SpecificPermission SpecificPermission, PermissionLevel MinimumLevel)[] specifics)
            => Create(PermissionLevel.Execute, specifics);
    }
}
