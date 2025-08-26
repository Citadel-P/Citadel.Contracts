namespace Hosting.DockerClient.Models.Images;

public sealed record ImageInspectResult(
    string Id,
    long Size,
    string Created,
    ICollection<string> Env,
    ICollection<string> Cmd,
    ICollection<string> RepoTags,
    IDictionary<string, string> Containers,
    ICollection<string> Volumes,
    ICollection<string> ExposedPorts,
    ICollection<HistoryResponseItem> Layers,
    IDictionary<string, string> Labels);
