using Hosting.DockerClient.Models.Volumes;

namespace Hosting.DockerClient.Mappers;

internal static class VolumeMappers
{
    public static VolumeResult Map(this Volume volume, UsageData? usageData = null, IEnumerable<ContainerVolume>? containers = null)
    {
        return new VolumeResult
        (
            Name: volume.Name,
            Scope: volume.Scope?.ToString() ?? string.Empty,
            Driver: volume.Driver,
            Mountpoint: volume.Mountpoint,
            CreatedAt: volume.CreatedAt,
            UsageData: usageData is not null
                ? new UsageData
                {
                    RefCount = usageData.RefCount,
                    Size = usageData.Size
                }
                : null,
            Containers: containers,
            ClusterVolume: volume.ClusterVolume,
            InUse: usageData?.RefCount > 0 || containers?.Count() > 0,
            Labels: volume.Labels?.ToDictionary() ?? [],
            Options: volume.Options?.ToDictionary() ?? [],
            Status: volume.Status?.ToDictionary(s => s.Key, s => s.Value?.ToString() ?? string.Empty) ?? []
        );
    }

}
