namespace Hosting.DockerClient.Models.Networks;

public sealed record NetworkResult(
    string Id,
    string Name,
    bool InUse,
    string Driver,
    string Scope,
    bool EnableIPv4,
    bool EnableIPv6,
    bool Internal,
    bool Attachable,
    bool Ingress,
    bool ConfigOnly,
    string? CreatedAt,
    string? ConfigFromNetworkName = null,
    IPAM? Ipam = null,
    IDictionary<string, string>? Options = null,
    IDictionary<string, string>? Labels = null)
{
    public bool InUse { get; set; } = InUse;
}