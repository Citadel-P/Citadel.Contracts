namespace Hosting.DockerClient.Models.Platforms;

public enum DockerPruneResource
{
    All,
    Volume,
    Network,
    Image,
    Build
}

public sealed record PlatformPruneResult(
    DockerPruneResource Resource,
    long SpaceReclaimed,
    IReadOnlyList<string> VolumesDeleted,
    IReadOnlyList<string> NetworksDeleted,
    IReadOnlyList<string> ImagesDeleted,
    IReadOnlyList<string> BuildCacheDeleted)
{
    public static PlatformPruneResult Empty(DockerPruneResource resource) => new(resource, 0, [], [], [], []);

    public static PlatformPruneResult Combine(DockerPruneResource resource, IEnumerable<PlatformPruneResult> results)
    {
        var items = results.ToArray();
        return new PlatformPruneResult(
            resource,
            items.Sum(item => item.SpaceReclaimed),
            [.. items.SelectMany(item => item.VolumesDeleted)],
            [.. items.SelectMany(item => item.NetworksDeleted)],
            [.. items.SelectMany(item => item.ImagesDeleted)],
            [.. items.SelectMany(item => item.BuildCacheDeleted)]);
    }
}
