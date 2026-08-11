using Hosting.Common;
using Hosting.DockerClient.Models.Platforms;

namespace Hosting.DockerClient.Mappers;

internal static class PlatformMappers
{
    public static PlatformInfoResult Map(
        this SystemInfo response,
        string apiVersion,
        string minimumApiVersion,
        Swarm? swarm,
        long? serviceCount = null,
        long? runningTaskCount = null)
    {
        return new PlatformInfoResult
        (
            Id: response.ID,
            AgentVersion: Constants.CompatibilityVersion,
            NetworkCount: 0, // Placeholder, will be set later
            VolumeCount: 0, // Placeholder, will be set later
            CreatedAt: DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            Architecture: response.Architecture,
            OperatingSystem: response.OperatingSystem,
            ServerVersion: response.ServerVersion,
            ApiVersion: apiVersion,
            MinimumApiVersion: minimumApiVersion,
            Driver: response.Driver,
            ImageCount: response.Images ?? 0,
            OsType: response.OSType,
            OsVersion: response.OSVersion,
            MemoryTotal: response.MemTotal ?? 0,
            CpuCount: response.NCPU ?? 0,
            Hostname: response.Name,
            SwarmInfo: response.Swarm?.Map(swarm, serviceCount, runningTaskCount)
        );
    }

    public static SwarmInfoResult Map(
        this SwarmInfo response,
        Swarm? swarm,
        long? serviceCount = null,
        long? runningTaskCount = null)
    {
        return new SwarmInfoResult
        (
            NodeId: response.NodeID,
            ControlAvailable: response.ControlAvailable ?? false,
            Error: response.Error,
            NodeAddress: response.NodeAddr,
            Nodes: response.Nodes ?? 0,
            Managers: response.Managers ?? 0,
            LocalNodeState: response.LocalNodeState?.ToString() ?? string.Empty,
            RemoteManagers: response.RemoteManagers?.Select(s => new SwarmPeerResult(Address: s.Addr, NodeId: s.NodeID )) ?? [],
            ClusterId: swarm?.ID ?? response.Cluster?.ID,
            ClusterCreatedAt: DateTimeOffset.TryParse(swarm?.CreatedAt ?? response.Cluster?.CreatedAt, out var createdAt) ? createdAt : null,
            ServiceCount: serviceCount,
            RunningTaskCount: runningTaskCount
        );
    }

    public static PlatformStreamResult Map(this PlatformInfoResult platformInfo)
    {
        return new PlatformStreamResult
        (
            CpuCount: platformInfo.CpuCount,
            ImageCount: platformInfo.ImageCount,
            VolumeCount: platformInfo.VolumeCount,
            MemoryTotal: platformInfo.MemoryTotal,
            NetworkCount: platformInfo.NetworkCount,
            AgentVersion: platformInfo.AgentVersion,
            PlatformStatistics: platformInfo.PlatformStatistics,
            ImageUsedBytes: platformInfo.ImageUsedBytes,
            VolumeUsedBytes: platformInfo.VolumeUsedBytes
        );
    }
}
