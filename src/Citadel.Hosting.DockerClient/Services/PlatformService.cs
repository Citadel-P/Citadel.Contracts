using System.Runtime.CompilerServices;
using Hosting.Common;
using Hosting.Common.ErrorTypes;
using Hosting.DockerClient.Extensions;
using Hosting.DockerClient.Mappers;
using Hosting.DockerClient.Models.Platforms;
using LightResults;
using Refit;

namespace Hosting.DockerClient.Services;

public interface IPlatformService
{
    Task<Result<HealthCheckResult>> HealthCheck(CancellationToken cancellationToken);
    Task<Result<PlatformInfoResult>> GetPlatformInfo(CancellationToken cancellationToken);

    IAsyncEnumerable<PlatformStreamResult> StreamPlatformStatsAsync(int intervalMs, CancellationToken cancellationToken);
}

internal class PlatformService(IDockerClient dockerClient, IContainerService containerService) : IPlatformService
{
    public async Task<Result<HealthCheckResult>> HealthCheck(CancellationToken cancellationToken)
    {
        try
        {
            await dockerClient.SystemPing(cancellationToken);
            return new HealthCheckResult(true);
        }
        catch
        {
            return new HealthCheckResult(false);
        }
    }

    public async Task<Result<PlatformInfoResult>> GetPlatformInfo(CancellationToken cancellationToken)
    {
        try
        {
            var sysInfo = await dockerClient.SystemInfo(cancellationToken);
            var networksTsk = dockerClient.NetworkList(null, cancellationToken);
            var volumesTsk = dockerClient.VolumeList(null, cancellationToken);
            var cpuCount = Math.Max(1, sysInfo.NCPU ?? 1);
            var statsTsk = GetSystemStats(sysInfo.MemTotal ?? 0, cpuCount, cancellationToken);

            var stats = await statsTsk;
            var networks = await networksTsk;
            var volumes = await volumesTsk;

            var message = sysInfo.Map() with
            {
                Id = sysInfo.ID,
                NetworkCount = Convert.ToInt16(networks.Count),
                VolumeCount = Convert.ToInt16(volumes.Volumes.Count),
                CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                PlatformStatistics = new PlatformStatResult(
                    MemoryUsage: stats.MemoryUsage,
                    CpuUsage: stats.CpuUsage,
                    RxBytes: stats.RxBytes,
                    TxBytes: stats.TxBytes,
                    ContainerCount: stats.ContainerCount,
                    ContainersRunning: stats.ContainersRunning,
                    ContainersPaused: stats.ContainersPaused,
                    ContainersStopped: stats.ContainersStopped
                    )
            };
            
            return message;
        }
        catch (ApiException ex)
        {
            return ex.ToError<PlatformInfoResult>();
        }
        catch (Exception ex)
        {
            return Result.Failure<PlatformInfoResult>(new InternalServerError(ex.Message));
        }
    }

    private async Task<PlatformStatResult> GetSystemStats(long memTotal, long cpuCount, CancellationToken cancellationToken)
    {
        var containers = await dockerClient.ContainerList(
            all: true,
            limit: null,
            size: null,
            filters: null,
            cancellationToken);

        int runningCount = 0, pausedCount = 0, stoppedCount = 0;

        double totalMemUsage = 0;
        double totalCpuUsage = 0;
        double totalRxBytes = 0;
        double totalTxBytes = 0;

        await Parallel.ForEachAsync(containers, new ParallelOptions
        {
            MaxDegreeOfParallelism = 4,
            CancellationToken = cancellationToken
        },
        async (container, ct) =>
        {
            switch (container.State)
            {
                case ContainerSummaryState.Running:
                    Interlocked.Increment(ref runningCount);
                    break;
                case ContainerSummaryState.Paused:
                    Interlocked.Increment(ref pausedCount);
                    break;
                case ContainerSummaryState.Exited:
                    Interlocked.Increment(ref stoppedCount);
                    break;
            }

            if (container.State != ContainerSummaryState.Running)
                return;

            var stats = await containerService.GetStats(container.Id, ct).ConfigureAwait(false);
            if (stats is null)
                return;

            var memUsagePercent = memTotal > 0
                ? (stats.Value.MemoryActive / (double)memTotal) * 100.0
                : 0;

            Helpers.InterlockedAdd(ref totalRxBytes, stats.Value.RxBytes);
            Helpers.InterlockedAdd(ref totalTxBytes, stats.Value.TxBytes);
            Helpers.InterlockedAdd(ref totalMemUsage, memUsagePercent);
            Helpers.InterlockedAdd(ref totalCpuUsage, stats.Value.CpuUsage);
        });

        return new PlatformStatResult(
            ContainerCount: containers.Count,
            ContainersRunning: runningCount,
            ContainersPaused: pausedCount,
            ContainersStopped: stoppedCount,
            MemoryUsage: totalMemUsage,
            CpuUsage: NormalizePlatformCpuUsage(totalCpuUsage, cpuCount),
            RxBytes: totalRxBytes,
            TxBytes: totalTxBytes
        );
    }

    private static double NormalizePlatformCpuUsage(double totalContainerCpuUsage, long cpuCount)
    {
        if (cpuCount <= 0)
            return Math.Round(totalContainerCpuUsage, 2);

        return Math.Round(totalContainerCpuUsage / cpuCount, 2);
    }

    public async IAsyncEnumerable<PlatformStreamResult> StreamPlatformStatsAsync(int intervalMs, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var platform = await GetPlatformInfo(cancellationToken);
            if (platform.IsSuccess(out var platformInfo))
            {
                yield return platformInfo.Map();
            }

            await Task.Delay(TimeSpan.FromMilliseconds(intervalMs), cancellationToken);
        }
    }
}
