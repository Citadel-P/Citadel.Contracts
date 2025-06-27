namespace Hosting.DockerClient.Models.Platforms;

public sealed record PlatformStatResult(
    double MemoryUsage,
    double CpuUsage,
    double RxBytes,
    double TxBytes);
