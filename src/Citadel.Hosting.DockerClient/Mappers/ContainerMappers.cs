using Hosting.DockerClient.Models.Containers;

namespace Hosting.DockerClient.Mappers;

internal static class ContainerMappers
{
    private const string CitadelStackIdLabel = "com.citadel.stack-id";

    public static IEnumerable<ContainerResult> Map(this ICollection<ContainerSummary> containers)
    => containers.Select(Map);

    public static ContainerResult Map(this ContainerSummary container)
    {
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
            Stack: container.Labels.TryGetValue("com.docker.compose.project", out var stack) == true ? stack : null,
            StackId: GetStackId(container.Labels)
        );
    }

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
