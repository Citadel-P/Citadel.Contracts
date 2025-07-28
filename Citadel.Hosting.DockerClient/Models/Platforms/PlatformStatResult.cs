namespace Hosting.DockerClient.Models.Platforms;

public class PlatformStatResult(
    double memoryUsage,
    double cuUsage,
    double rxBytes,
    double txBytes)
{
    public PlatformStatResult() : this (0, 0, 0, 0)
    {
    }

    public double MemoryUsage { get; private set; } = memoryUsage;
    public double CpuUsage { get; private set; } = cuUsage;
    public double RxBytes { get; private set; } = rxBytes;
    public double TxBytes { get; private set; } = txBytes;

    public void ReInitialize(
       double memoryUsage,
       double cpuUsage,
       double rxBytes,
       double txBytes)
    {
        MemoryUsage = memoryUsage;
        CpuUsage = cpuUsage;
        RxBytes = rxBytes;
        TxBytes = txBytes;
    }

    public void Reset()
    {
        MemoryUsage = 0;
        CpuUsage = 0;
        RxBytes = 0;
        TxBytes = 0;
    }
}
