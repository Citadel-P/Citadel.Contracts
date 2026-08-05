using Hosting.DockerClient.Models.Containers;
using Hosting.DockerClient.Models.Images;
using Hosting.DockerClient.Models.Networks;
using Hosting.DockerClient.Models.Volumes;

namespace Hosting.DockerClient.Models.Platforms;

public abstract record DaemonEventResult
{
    public string Action { get; init; }
    public EventMessageScope Scope { get; init; }
}

public sealed record DaemonResourceResult : DaemonEventResult
{
    public EventMessageType Type { get; init; }
    public string ResourceId { get; init; } = string.Empty;
}

public sealed record DaemonContainerResult : DaemonEventResult
{
    public string ContainerId { get; init; }
    public ContainerResult Container { get; init; }
}

public sealed record DaemonImageResult : DaemonEventResult
{
    public string ImageId { get; init; }
    public ImageResult? Image { get; init; }
}

public sealed record DaemonVolumeResult : DaemonEventResult
{
    public string VolumeId { get; init; }
    public VolumeResult? Volume { get; init; }
}

public sealed record DaemonNetworkResult : DaemonEventResult
{
    public string NetworkId { get; init; }
    public NetworkResult? Network { get; init; }
}
