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
            ports: container.Ports,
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
            ports: container.Ports,
            status: container.Status,
            created: container.Created,
            imageID: container.ImageID,
            name: container.Names?.ElementAt(0) ?? "N/A",
            stack: container.Labels.TryGetValue("com.docker.compose.project", out var stack) == true ? stack : null);
    }
}
