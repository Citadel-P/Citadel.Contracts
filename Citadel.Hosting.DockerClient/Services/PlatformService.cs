using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Hosting.Common.ErrorTypes;
using Hosting.Common.ObjectPoolManager;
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

internal class PlatformService(IDockerClient dockerClient, IContainerService containerService, IObjectPoolManager objectPoolManager) : IPlatformService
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
            var statsTsk = GetSystemStats(sysInfo.MemTotal ?? 0, cancellationToken);

            using var stats = await statsTsk;
            var networks = await networksTsk;
            var volumes = await volumesTsk;

            var message = sysInfo.Map() with
            {
                Id = sysInfo.ID,
                NetworkCount = Convert.ToInt16(networks.Count),
                VolumeCount = Convert.ToInt16(volumes.Volumes.Count),
                CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                PlatformStatistics = new PlatformStatResult(
                    memoryUsage: stats.Value.MemoryUsage,
                    cuUsage: stats.Value.CpuUsage,
                    rxBytes: stats.Value.RxBytes,
                    txBytes: stats.Value.TxBytes,
                    containerCount: stats.Value.ContainerCount,
                    containersRunning: stats.Value.ContainersRunning,
                    containersPaused: stats.Value.ContainersPaused,
                    containersStopped: stats.Value.ContainersStopped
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

    private async Task<PooledHandle<PlatformStatResult>> GetSystemStats(long memTotal, CancellationToken cancellationToken)
    {
        var containers = await dockerClient.ContainerList(all: true, null, null, null, cancellationToken);

        int runningCount = 0, pausedCount = 0, stoppedCount = 0;

        var pooledTotalStats = objectPoolManager.GetPooled<PlatformStatResult>();
        var totalStats = pooledTotalStats.Value;
        totalStats.Reset();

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

            var containerStat = await containerService.GetStats(container.Id, ct).ConfigureAwait(false);

            if (containerStat != null)
            {
                double memUsage = memTotal > 0 ? (containerStat.MemoryActive / memTotal) * 100.0 : 0;

                // Aggregate directly into totalStats without intermediate pooled object
                lock (totalStats)
                {
                    totalStats.ReInitialize(
                        memoryUsage: totalStats.MemoryUsage + memUsage,
                        cpuUsage: totalStats.CpuUsage + containerStat.CpuUsage,
                        rxBytes: totalStats.RxBytes + containerStat.RxBytes,
                        txBytes: totalStats.TxBytes + containerStat.TxBytes);
                }
            }
        });

        totalStats.UpdateContainersInfo(
            containerCount: containers.Count,
            containersRunning: runningCount,
            containersPaused: pausedCount,
            containersStopped: stoppedCount);

        return pooledTotalStats;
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
