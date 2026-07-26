namespace Hosting.DockerClient.Models.Platforms;

public record struct PlatformStatResult(
    double MemoryUsage,
    double CpuUsage,
    double RxBytes,
    double TxBytes,
    int ContainerCount,
    int ContainersRunning,
    int ContainersPaused,
    int ContainersStopped,
    long? DiskUsedBytes = null,
    long? DiskTotalBytes = null,
    double? DiskUsage = null
    );

