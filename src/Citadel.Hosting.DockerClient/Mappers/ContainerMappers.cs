using Hosting.DockerClient.Compose.Parser;
using Hosting.DockerClient.Models.Containers;

namespace Hosting.DockerClient.Mappers;

internal static class ContainerMappers
{
    public static IEnumerable<ContainerResult> Map(this ICollection<ContainerSummary> containers)
    => containers.Select(Map);

    public static ContainerResult Map(this ContainerSummary container)
    {
        return new ContainerResult
        (
            id: container.Id,
            image: container.Image,
            state: container.State,
            ports: container.Ports?.Map(),
            status: container.Status,
            created: container.Created,
            imageID: container.ImageID,
            name: container.Names?.ElementAt(0) ?? "N/A",
            stack: container.Labels.TryGetValue("com.docker.compose.project", out var stack) == true ? stack : null
        );
    }

    public static void Map(this ContainerSummary container, ContainerResult destination, string? id = null)
    {
        destination.ReInitialize(
            id: id ?? container.Id,
            image: container.Image,
            state: container.State,
            ports: container.Ports?.Map(),
            status: container.Status,
            created: container.Created,
            imageID: container.ImageID,
            name: container.Names?.ElementAt(0) ?? "N/A",
            stack: container.Labels.TryGetValue("com.docker.compose.project", out var stack) == true ? stack : null);
    }

    private static Dictionary<string, IReadOnlyList<PortBinding>> Map(this ICollection<Port> ports)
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

    public static Dictionary<string, EndpointSettings> Map(this Dictionary<string, ServiceNetworkConfig> pairs)
    {
        var result = new Dictionary<string, EndpointSettings>();
        foreach (var (k, v) in pairs) 
        {
            result[k] = v.Map();
        }
        return result;
    }

    public static EndpointSettings Map(this ServiceNetworkConfig networkConfig)
    {
        return new EndpointSettings()
        {
            Aliases = networkConfig.Aliases,
            GwPriority = networkConfig.Priority,
            IPAMConfig = new EndpointIPAMConfig
            {
                IPv4Address = networkConfig.IPv4Address,
                IPv6Address = networkConfig.IPv6Address,
                LinkLocalIPs = networkConfig.Aliases
            },
        };
    }
}
