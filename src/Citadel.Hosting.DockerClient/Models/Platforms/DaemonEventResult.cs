using Hosting.DockerClient.Models.Containers;
using Hosting.DockerClient.Models.Images;

namespace Hosting.DockerClient.Models.Platforms;

public abstract record DaemonEventResult
{
    public string Action { get; init; }
}

public record DaemonContainerResult : DaemonEventResult
{
    public string ContainerId { get; init; }
    public ContainerResult Container { get; init; }
}

public record DaemonImageResult : DaemonEventResult
{
    public string ImageId { get; init; }
    public ImageResult Image { get; init; }
}