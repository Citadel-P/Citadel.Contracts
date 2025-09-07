namespace Hosting.DockerClient.Models.Volumes;

public record VolumeResult(
    bool InUse,
    string Name,
    string Scope,
    string Driver,
    string CreatedAt,
    string Mountpoint,
    UsageData? UsageData,
    ClusterVolume? ClusterVolume,
    IEnumerable<ContainerVolume>? Containers,
    IDictionary<string, string> Status,
    IDictionary<string, string> Labels,
    IDictionary<string, string> Options);

public sealed record ContainerVolume(
    string Id,
    string Name,
    string Image,
    string ImageId,
    ContainerSummaryState State,
    Dictionary<string, string> Networks,
    Dictionary<string, IReadOnlyList<PortBinding>> Ports);

public sealed record DeleteVolumeResult();