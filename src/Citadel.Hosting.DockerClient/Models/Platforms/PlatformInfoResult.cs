namespace Hosting.DockerClient.Models.Platforms;

public sealed record PlatformInfoResult(
    string Id,
    long CreatedAt,
    int NetworkCount,
    int VolumeCount,
    string AgentVersion,
    long ImageCount,
    string Driver,
    string OperatingSystem,
    string OsVersion,
    string OsType,
    string Architecture,
    long CpuCount,
    long MemoryTotal,
    string ServerVersion,
    string ApiVersion,
    string MinimumApiVersion,
    SwarmInfoResult? SwarmInfo,
    PlatformStatResult? PlatformStatistics = null,
    string? AgentRuntimeImage = null,
    long? ImageUsedBytes = null,
    long? VolumeUsedBytes = null,
    string? Hostname = null);

public sealed record PlatformStreamResult (
    int NetworkCount,
    int VolumeCount,
    long ImageCount,
    long CpuCount,
    long MemoryTotal,
    string AgentVersion,
    PlatformStatResult? PlatformStatistics,
    long? ImageUsedBytes = null,
    long? VolumeUsedBytes = null
    );
