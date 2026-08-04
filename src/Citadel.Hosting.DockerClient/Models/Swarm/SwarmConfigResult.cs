namespace Hosting.DockerClient.Models.Swarm;

public sealed record SwarmConfigResult(
    string Id,
    long VersionIndex,
    string Name,
    string? TemplatingDriver,
    IReadOnlyDictionary<string, string> Labels,
    DateTimeOffset? CreatedAt,
    DateTimeOffset? UpdatedAt);
