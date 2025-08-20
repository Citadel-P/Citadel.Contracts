namespace Hosting.DockerClient.Models.Networks;

public record InspectNetworkResult(
    string Id,
    string Name,
    string Driver,
    string Scope,
    bool EnableIPv4,
    bool EnableIPv6,
    bool Internal,
    string Created,
    bool Attachable,
    bool Ingress,
    bool ConfigOnly,
    string? ConfigFromNetworkName = null,
    IPAM? Ipam = null,
    IReadOnlyList<PeerInfo>? Peers = null,
    IDictionary<string, string>? Options = null,
    IDictionary<string, string>? Labels = null,
    IDictionary<string, NetworkContainer>? Containers = null);
