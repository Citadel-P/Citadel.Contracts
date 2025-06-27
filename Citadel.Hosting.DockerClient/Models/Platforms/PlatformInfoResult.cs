namespace Hosting.DockerClient.Models.Platforms;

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

public sealed record PlatformStreamResult (
    int NetworkCount,
    int VolumeCount,
    long ContainerCount,
    long ContainersRunning,
    long ContainersPaused,
    long ContainersStopped,
    long ImageCount,
    long CpuCount,
    long MemoryTotal,
    PlatformStatResult PlatformStatistics
    );