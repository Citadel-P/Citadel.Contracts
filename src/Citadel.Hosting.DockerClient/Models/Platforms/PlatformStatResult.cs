namespace Hosting.DockerClient.Models.Platforms;

public record struct PlatformStatResult(
    double MemoryUsage,
    double CpuUsage,
    long RxBytes,
    long TxBytes,
    int ContainerCount,
    int ContainersRunning,
    int ContainersPaused,
    int ContainersStopped
    );

