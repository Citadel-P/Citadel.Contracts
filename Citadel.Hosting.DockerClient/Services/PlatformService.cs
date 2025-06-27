using System.Runtime.CompilerServices;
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
    Task<PlatformStatResult> GetSystemStats(long memTotal, CancellationToken cancellationToken);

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
            var statsTsk = GetSystemStats(sysInfo.MemTotal ?? 0, cancellationToken);

            var stats = await statsTsk;
            var networks = await networksTsk;
            var volumes = await volumesTsk;

            var message = sysInfo.Map() with
            {
                Id = sysInfo.ID,
                NetworkCount = Convert.ToInt16(networks.Count),
                VolumeCount = Convert.ToInt16(volumes.Volumes.Count),
                CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                PlatformStatistics = new PlatformStatResult
                (
                    MemoryUsage: stats.MemoryUsage,
                    CpuUsage: stats.CpuUsage,
                    RxBytes: stats.RxBytes,
                    TxBytes: stats.TxBytes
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

    public async Task<PlatformStatResult> GetSystemStats(long memTotal, CancellationToken cancellationToken)
    {
        double totalMemoryUsage = 0;
        double totalCpuUsage = 0;
        double totalRxBytes = 0;
        double totalTxBytes = 0;

        // Fetch containers
        var containers = await dockerClient.ContainerList(null, null, null, null, cancellationToken);

        // Process containers in parallel
        var results = await Task.WhenAll(containers.Select(async container =>
        {
            var containerStat = await containerService.GetStats(container.Id, cancellationToken);
            if (containerStat != null)
            {
                return new PlatformStatResult(
                    memTotal > 0 ? (containerStat.MemoryUsage / memTotal) * 100.0 : 0,
                    containerStat.CpuUsage,
                    containerStat.RxBytes,
                    containerStat.TxBytes
                );
            }
            return new PlatformStatResult(0, 0, 0, 0);
        }));

        // Aggregate results
        foreach (var result in results)
        {
            totalMemoryUsage += result.MemoryUsage;
            totalCpuUsage += result.CpuUsage;
            totalRxBytes += result.RxBytes;
            totalTxBytes += result.TxBytes;
        }
        return new PlatformStatResult(totalMemoryUsage, totalCpuUsage, totalRxBytes, totalTxBytes);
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
