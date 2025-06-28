namespace Hosting.DockerClient.Models.Volumes;

public sealed record VolumeResult(
    bool InUse,
    string Name,
    string Scope,
    string Driver,
    string CreatedAt,
    string Mountpoint,
    UsageData? UsageData,
    ClusterVolume? ClusterVolume,
    IDictionary<string, string> Status,
    IDictionary<string, string> Labels,
    IDictionary<string, string> Options);

public sealed record DeleteVolumeResult();