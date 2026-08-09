using Hosting.DockerClient.Models.Containers;

namespace Hosting.DockerClient.Mappers;

internal static class ContainerMappers
{
    private const string CitadelStackIdLabel = "com.citadel.stack-id";
    private const string CitadelSystemLabel = "com.citadel.system";
    private const string CitadelSystemRoleLabel = "com.citadel.system-role";
    private const string CitadelLabelPrefix = "com.citadel.";
    private const string LegacyCitadelLabelPrefix = "x-citadel.";
    private const string ComposeProjectLabel = "com.docker.compose.project";
    private const string SwarmStackNamespaceLabel = "com.docker.stack.namespace";

    public static IEnumerable<ContainerResult> Map(this ICollection<ContainerSummary> containers)
    => containers.Select(Map);

    public static ContainerResult Map(this ContainerSummary container)
    {
        var isSystem = IsSystemContainer(container.Labels);
        return new ContainerResult
        (
            Id: container.Id,
            Image: container.Image,
            State: container.State,
            Ports: container.Ports?.Map(),
            Status: container.Status,
            Created: container.Created,
            ImageID: container.ImageID,
            Name: container.Names?.ElementAt(0) ?? "N/A",
            Stack: GetStack(container.Labels),
            StackId: GetStackId(container.Labels),
            IsSystem: isSystem,
            SystemRole: isSystem ? GetSystemRole(container.Labels) : null,
            HasCitadelOwnershipLabels: HasCitadelOwnershipLabels(container.Labels),
            IsSwarmTask: IsSwarmTask(container.Labels)
        );
    }

    internal static bool IsSwarmTask(IDictionary<string, string>? labels)
        => labels?.ContainsKey("com.docker.swarm.task.id") == true;

    private static string? GetStack(IDictionary<string, string>? labels)
    {
        if (labels is null)
            return null;
        if (labels.TryGetValue(ComposeProjectLabel, out var composeProject) && !string.IsNullOrWhiteSpace(composeProject))
            return composeProject;
        return IsSwarmTask(labels)
               && labels.TryGetValue(SwarmStackNamespaceLabel, out var stackNamespace)
               && !string.IsNullOrWhiteSpace(stackNamespace)
            ? stackNamespace
            : null;
    }

    private static bool HasCitadelOwnershipLabels(IDictionary<string, string>? labels)
        => labels?.Keys.Any(label =>
            label.StartsWith(CitadelLabelPrefix, StringComparison.OrdinalIgnoreCase)
            || label.StartsWith(LegacyCitadelLabelPrefix, StringComparison.OrdinalIgnoreCase)) == true;

    private static bool IsSystemContainer(IDictionary<string, string>? labels)
        => labels is not null
           && labels.TryGetValue(CitadelSystemLabel, out var value)
           && string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);

    private static string? GetSystemRole(IDictionary<string, string>? labels)
        => labels is not null && labels.TryGetValue(CitadelSystemRoleLabel, out var role)
            ? role
            : null;

    private static Guid? GetStackId(IDictionary<string, string>? labels)
    {
        if (labels is null || !labels.TryGetValue(CitadelStackIdLabel, out var value))
            return null;

        return Guid.TryParse(value, out var stackId)
            ? stackId
            : null;
    }

    public static Dictionary<string, IReadOnlyList<PortBinding>> Map(this ICollection<Port> ports)
    {
        var result = new Dictionary<string, IReadOnlyList<PortBinding>>(ports.Count, StringComparer.OrdinalIgnoreCase);

        foreach (var port in ports)
        {
            if (port.PublicPort is null || port.IP is null)
                continue;

            var key = port.PrivatePort.ToString() + "/" + port.Type;

            if (!result.TryGetValue(key, out var list))
            {
                var newList = new List<PortBinding>(1);
                result[key] = newList;
                list = newList;
            }

            ((List<PortBinding>)list).Add(new PortBinding
            {
                HostIp = port.IP,
                HostPort = port.PublicPort.Value.ToString()
            });
        }

        return result;
    }
}
