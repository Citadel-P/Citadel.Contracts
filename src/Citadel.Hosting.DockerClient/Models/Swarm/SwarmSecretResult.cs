namespace Hosting.DockerClient.Models.Swarm;

public sealed record SwarmSecretResult(
    string Id,
    long VersionIndex,
    string Name,
    string? Driver,
    IReadOnlyDictionary<string, string> Labels,
    DateTimeOffset? CreatedAt,
    DateTimeOffset? UpdatedAt);
