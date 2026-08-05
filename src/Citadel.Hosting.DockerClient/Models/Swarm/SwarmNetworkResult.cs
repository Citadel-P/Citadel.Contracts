namespace Hosting.DockerClient.Models.Swarm;

public sealed record SwarmNetworkResult(
    string Id,
    string Name,
    string Scope,
    string Driver,
    bool IsAttachable,
    bool IsInternal,
    bool IsIngress,
    bool IsEncrypted,
    bool EnableIPv6,
    IReadOnlyList<string> Subnets,
    IReadOnlyDictionary<string, string> Labels,
    DateTimeOffset? CreatedAt);
