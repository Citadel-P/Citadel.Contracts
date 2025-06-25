namespace Hosting.DockerClient.Models;

public sealed record PlatformInfoResult(
    string Id,
    long CreatedAt,
    int NetworkCount,
    int VolumeCount,
    string AgentVersion,
    long ContainerCount,
    long ContainersRunning,
    long ContainersPaused,
    long ContainersStopped,
    long ImageCount,
    string Driver,
    string OperatingSystem,
    string OsVersion,
    string OsType,
    string Architecture,
    long CpuCount,
    long MemoryTotal,
    string ServerVersion,
    SwarmInfoResult? SwarmInfo,
    PlatformStatResult? PlatformStatistics = null);


public sealed record SwarmInfoResult(
    string NodeId,
    string NodeAddress,
    string LocalNodeState,
    bool ControlAvailable,
    string? Error,
    IEnumerable<SwarmPeerResult> RemoteManagers,
    long Nodes,
    long Managers);

public sealed record SwarmPeerResult(string NodeId, string Address);

public sealed record PlatformStatResult(
    double MemoryUsage,
    double CpuUsage,
    double RxBytes,
    double TxBytes);

