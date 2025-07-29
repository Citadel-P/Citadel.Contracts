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
                    txBytes: stats.Value.TxBytes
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
        var containers = await dockerClient.ContainerList(null, null, null, null, cancellationToken);
        var channel = Channel.CreateBounded<PlatformStatResult>(new BoundedChannelOptions(containers.Count)
        {
            FullMode = BoundedChannelFullMode.Wait
        });

        var producer = Task.Run(async () =>
        {
            await Parallel.ForEachAsync(containers, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellationToken }, async (container, ct) =>
            {
                var containerStat = await containerService.GetStats(container.Id, ct);
                var result = objectPoolManager.Get<PlatformStatResult>();
                if (containerStat != null)
                {
                    result.ReInitialize(
                        memoryUsage: memTotal > 0 ? (containerStat.MemoryActive / memTotal) * 100.0 : 0,
                        cpuUsage: containerStat.CpuUsage,
                        rxBytes: containerStat.RxBytes,
                        txBytes: containerStat.TxBytes);
                }
                else
                {
                    result.Reset();
                }
                await channel.Writer.WriteAsync(result, ct);
            });

            channel.Writer.Complete();
        }, cancellationToken);

        var pooledTotalStats = objectPoolManager.GetPooled<PlatformStatResult>();
        var totalStats = pooledTotalStats.Value;
        totalStats.Reset();

        await foreach (var result in channel.Reader.ReadAllAsync(cancellationToken))
        {
            totalStats.ReInitialize(
                memoryUsage: totalStats.MemoryUsage + result.MemoryUsage,
                cpuUsage: totalStats.CpuUsage + result.CpuUsage,
                rxBytes: totalStats.RxBytes + result.RxBytes,
                txBytes: totalStats.TxBytes + result.TxBytes);

            objectPoolManager.Return(result);
        }

        await producer;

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
