using Hosting.DockerClient.Models.Volumes;

namespace Hosting.DockerClient.Mappers;

internal static class VolumeMappers
{
    public static VolumeResult Map(this Volume volume, UsageData? usage = null)
    {
        return new VolumeResult
        (
            Name: volume.Name,
            Scope: volume.Scope?.ToString(),
            Driver: volume.Driver,
            Mountpoint: volume.Mountpoint,
            CreatedAt: volume.CreatedAt,
            UsageData: usage is not null
                ? new UsageData
                {
                    RefCount = usage.RefCount,
                    Size = usage.Size
                }
                : null,
            ClusterVolume: volume.ClusterVolume,
            InUse: usage?.RefCount > 0,
            Labels: volume.Labels?.ToDictionary() ?? [],
            Options: volume.Options?.ToDictionary() ?? [],
            Status: volume.Status?.ToDictionary(s => s.Key, s => s.Value.ToString()) ?? []
        );
    }
}
