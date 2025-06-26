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
            Id: container.Id,
            Image: container.Image,
            State: container.State,
            Ports: container.Ports,
            Status: container.Status,
            Created: container.Created,
            ImageID: container.ImageID,
            Name: container.Names?.ElementAt(0) ?? "N/A",
            Stack: container.Labels.TryGetValue("com.docker.compose.project", out var stack) == true ? stack : null
        );
    }
}
