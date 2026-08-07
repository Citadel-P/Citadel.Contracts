namespace Hosting.DockerClient.Models.Swarm;

public sealed record SwarmServiceResult(
    string Id,
    long VersionIndex,
    string Name,
    string Mode,
    string Image,
    int RunningTaskCount,
    int DesiredTaskCount,
    string UpdateState,
    string? UpdateMessage,
    IReadOnlyList<string> Ports,
    IReadOnlyList<string> NetworkIds,
    IReadOnlyList<string> SecretIds,
    IReadOnlyList<string> ConfigIds,
    IReadOnlyDictionary<string, string> Labels,
    DateTimeOffset? CreatedAt,
    DateTimeOffset? UpdatedAt,
    string RuntimeHash = "",
    long ForceUpdate = 0,
    SwarmServiceMutationSpec? Definition = null,
    IReadOnlyList<string>? AdoptionWarnings = null);
