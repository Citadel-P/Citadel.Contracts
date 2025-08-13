namespace Hosting.DockerClient.Models.Platforms;

public class PlatformStatResult(
    double memoryUsage,
    double cuUsage,
    double rxBytes,
    double txBytes,
    int containerCount,
    int containersRunning,
    int containersPaused,
    int containersStopped
    )
{
    public PlatformStatResult() : this (0, 0, 0, 0, 0, 0, 0, 0)
    {
    }

    public double MemoryUsage { get; private set; } = memoryUsage;
    public double CpuUsage { get; private set; } = cuUsage;
    public double RxBytes { get; private set; } = rxBytes;
    public double TxBytes { get; private set; } = txBytes;
    public int ContainerCount { get; private set; } = containerCount;
    public int ContainersRunning { get; private set; } = containersRunning;
    public int ContainersPaused { get; private set; } = containersPaused;
    public int ContainersStopped { get; private set; } = containersStopped;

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
        ContainerCount = 0;
        ContainersRunning = 0;
        ContainersPaused = 0;
        ContainersStopped = 0;
    }

    public void UpdateContainersInfo(
        int containerCount, 
        int containersRunning, 
        int containersPaused,
        int containersStopped)
    {
        ContainerCount = containerCount;
        ContainersRunning = containersRunning;
        ContainersPaused = containersPaused;
        ContainersStopped = containersStopped;
    }
}

