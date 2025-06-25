using Hosting.DockerClient.Models;
using Microsoft.Extensions.Logging;
using Refit;

namespace Hosting.DockerClient.Services;

public interface IContainerService
{
    Task<ContainerStatResult?> GetStats(string containerId, CancellationToken cancellationToken);
}

internal class ContainerService(IDockerClient dockerClient, ICacheService cacheService, ILogger<ContainerService> logger) : IContainerService
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(15);

    public async Task<ContainerStatResult?> GetStats(string containerId, CancellationToken cancellationToken)
    {
        try
        {
            var stat = await cacheService.GetOrCreateContainerStats(
                containerId,
                async ct =>
                {
                    var response = await dockerClient.ContainerStats(containerId, false, false, ct).ConfigureAwait(false);

                    var cache = response.MemoryStats.Stats?.TryGetValue("cache", out var obj) == true && obj is ulong c ? c : 0L;
                    var memoryUsage = response.MemoryStats.Usage - cache ?? 0d;
                    var memoryLimit = response.MemoryStats.Limit ?? 0d;

                    var cpuDelta = (response.CpuStats.CpuUsage.TotalUsage - response.PrecpuStats.CpuUsage.TotalUsage) ?? 0d;
                    var systemCpuDelta = (response.CpuStats.SystemCpuUsage - response.PrecpuStats.SystemCpuUsage) ?? 0d;
                    var numberCpus = response.CpuStats.OnlineCpus ?? response.CpuStats.CpuUsage.PercpuUsage?.Count ?? 1;
                    var cpuUsage = systemCpuDelta > 0
                        ? Math.Round((cpuDelta / systemCpuDelta) * numberCpus * 100.0, 2)
                        : 0;

                    long rxBytes = 0, txBytes = 0;
                    if (response.Networks != null)
                    {
                        foreach (var network in response.Networks.Values)
                        {
                            rxBytes += network.RxBytes;
                            txBytes += network.TxBytes;
                        }
                    }

                    return new ContainerStatResult
                    (
                        MemoryUsage: IsValidNumber(memoryUsage) ? memoryUsage : 0,
                        MemoryLimit: IsValidNumber(memoryLimit) ? memoryLimit : 0,
                        CpuUsage: IsValidNumber(cpuUsage) ? cpuUsage : 0,
                        RxBytes: IsValidNumber(rxBytes) ? rxBytes : 0,
                        TxBytes: IsValidNumber(txBytes) ? txBytes : 0
                    );
                },
                CacheDuration,
                cancellationToken);

            return stat;
        }
        catch (ApiException ex)
        {
            logger.LogError(ex, "Failed to get stats for container {ContainerId}", containerId);
            return null;
        }
    }

    private static bool IsValidNumber(double value) =>
        !double.IsNaN(value) && !double.IsInfinity(value);
}
