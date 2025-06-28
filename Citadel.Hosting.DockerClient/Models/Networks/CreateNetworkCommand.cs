namespace Hosting.DockerClient.Models.Networks;

public record CreateNetworkCommand(
    string Name,
    string? Driver,
    string? Scope,
    bool? Internal,
    bool? Attachable,
    bool? Ingress,
    bool? ConfigOnly,
    bool? EnableIPv6,
    bool? EnableIPv4,
    IPAM? Ipam,
    ConfigFrom? ConfigFrom,
    IReadOnlyDictionary<string, string> Options,
    IReadOnlyDictionary<string, string> Labels);

public record ConfigFrom(string NetworkName);
public record CreateNetworkResult(string Id);
