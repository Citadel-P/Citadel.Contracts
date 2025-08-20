using Hosting.DockerClient.Models.Networks;

namespace Hosting.DockerClient.Mappers;

internal static class NetworkMappers
{
    public static IEnumerable<NetworkResult> Map(this ICollection<Network> networks)
        => networks.Select(Map);

    public static NetworkResult Map(this Network network)
    {
        return new NetworkResult
        (
            Id: network.Id,
            InUse: false, // will be updated later
            Name: network.Name,
            Driver: network.Driver,
            Scope: network.Scope,
            EnableIPv4: network.EnableIPv4 ?? false,
            EnableIPv6: network.EnableIPv6 ?? false,
            Internal: network.Internal ?? false,
            Attachable: network.Attachable ?? false,
            Ingress: network.Ingress ?? false,
            ConfigOnly: network.ConfigOnly ?? false,
            CreatedAt: network.Created,
            ConfigFromNetworkName: network.ConfigFrom?.Network,
            Ipam: network.IPAM,
            Options: network.Options?.ToDictionary() ?? [],
            Labels: network.Labels?.ToDictionary() ?? []
        );
    }

    public static InspectNetworkResult MapInspect(this Network network) {
        return new
        (
            Id: network.Id,
            Name: network.Name,
            Driver: network.Driver,
            Scope: network.Scope,
            Created: network.Created,
            Labels: network.Labels ?? new Dictionary<string, string>() ,
            Options: network.Options ?? new Dictionary<string, string>(),
            Ingress: network.Ingress ?? false,
            Internal: network.Internal ?? false,
            EnableIPv4: network.EnableIPv4 ?? false,
            EnableIPv6: network.EnableIPv6 ?? false,
            Attachable: network.Attachable ?? false,
            ConfigOnly: network.ConfigOnly ?? false,
            ConfigFromNetworkName: network.ConfigFrom?.Network,
            Ipam: network.IPAM,
            Containers: network.Containers?.ToDictionary() ?? [],
            Peers: network.Peers?.ToList() ?? []
        );
    }
}
