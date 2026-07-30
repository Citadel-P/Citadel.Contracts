namespace Hosting.DockerClient.Models.Images;

public sealed record ImageInspectResult(
    string Id,
    long Size,
    string Os,
    string Created,
    string Architecture,
    ICollection<string> Env,
    ICollection<string> Cmd,
    ICollection<string> RepoTags,
    IEnumerable<ContainerImage> Containers,
    ICollection<string> Volumes,
    ICollection<string> ExposedPorts,
    ICollection<HistoryResponseItem> Layers,
    IDictionary<string, string> Labels,
    string? User = null,
    string? WorkingDir = null,
    ICollection<string>? EntryPoint = null,
    string? StopSignal = null);

public sealed record ContainerImage(
    string Id, 
    string Name, 
    ContainerSummaryState State,
    IEnumerable<string> Volumes, 
    Dictionary<string, string> Networks,
    Dictionary<string, IReadOnlyList<PortBinding>> Ports);
