using Hosting.DockerClient;
using Hosting.DockerClient.Services;

namespace Tests.Unit.DockerClient;

public sealed class ContainerStatsCalculatorTests
{
    [Fact]
    public void MemoryUsage_ShouldExcludeCgroupV1InactiveFileMemory()
    {
        var response = CreateMemoryResponse(
            usage: 1_000,
            new Dictionary<string, ulong?>
            {
                ["total_inactive_file"] = 250,
                ["inactive_file"] = 100
            });

        var usage = ContainerService.CalculateMemoryUsageWithoutCache(response);

        Assert.Equal(750UL, usage);
    }

    [Fact]
    public void MemoryUsage_ShouldExcludeCgroupV2InactiveFileMemory()
    {
        var response = CreateMemoryResponse(
            usage: 1_000,
            new Dictionary<string, ulong?>
            {
                ["inactive_file"] = 100
            });

        var usage = ContainerService.CalculateMemoryUsageWithoutCache(response);

        Assert.Equal(900UL, usage);
    }

    [Fact]
    public void MemoryUsage_ShouldFallBackToWindowsPrivateWorkingSet()
    {
        var response = new ContainerStatsResponse
        {
            MemoryStats = new ContainerMemoryStats
            {
                Privateworkingset = 640
            }
        };

        var usage = ContainerService.CalculateMemoryUsageWithoutCache(response);

        Assert.Equal(640UL, usage);
    }

    [Fact]
    public void MemoryCache_ShouldSupportCgroupV2FileCounter()
    {
        var response = CreateMemoryResponse(
            usage: 1_000,
            new Dictionary<string, ulong?>
            {
                ["file"] = 300
            });

        var cache = ContainerService.CalculateMemoryCache(response);

        Assert.Equal(300UL, cache);
    }

    [Fact]
    public void CpuUsage_ShouldFallBackToPerCpuCountWhenOnlineCpuCountIsZero()
    {
        var response = CreateCpuResponse(
            previousCpuUsage: 100,
            currentCpuUsage: 150,
            previousSystemUsage: 600,
            currentSystemUsage: 1_000,
            onlineCpus: 0,
            perCpuCount: 4);

        var usage = ContainerService.CalculateCpuUsage(response);

        Assert.Equal(50.0, usage);
    }

    [Fact]
    public void CpuUsage_ShouldReturnZeroWhenCountersReset()
    {
        var response = CreateCpuResponse(
            previousCpuUsage: 200,
            currentCpuUsage: 100,
            previousSystemUsage: 1_000,
            currentSystemUsage: 500,
            onlineCpus: 4,
            perCpuCount: 4);

        var usage = ContainerService.CalculateCpuUsage(response);

        Assert.Equal(0.0, usage);
    }

    private static ContainerStatsResponse CreateMemoryResponse(
        ulong usage,
        IDictionary<string, ulong?> stats) =>
        new()
        {
            MemoryStats = new ContainerMemoryStats
            {
                Usage = usage,
                Stats = stats
            }
        };

    private static ContainerStatsResponse CreateCpuResponse(
        ulong previousCpuUsage,
        ulong currentCpuUsage,
        ulong previousSystemUsage,
        ulong currentSystemUsage,
        int onlineCpus,
        int perCpuCount) =>
        new()
        {
            PrecpuStats = new ContainerCPUStats
            {
                CpuUsage = new ContainerCPUUsage
                {
                    TotalUsage = previousCpuUsage
                },
                SystemCpuUsage = previousSystemUsage
            },
            CpuStats = new ContainerCPUStats
            {
                CpuUsage = new ContainerCPUUsage
                {
                    TotalUsage = currentCpuUsage,
                    PercpuUsage = Enumerable.Repeat(0UL, perCpuCount).ToArray()
                },
                SystemCpuUsage = currentSystemUsage,
                OnlineCpus = onlineCpus
            }
        };
}
