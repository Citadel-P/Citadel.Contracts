using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Google.Api;
using Hosting.Common.ErrorTypes;
using Hosting.DockerClient.Extensions;
using Hosting.DockerClient.Mappers;
using Hosting.DockerClient.Models.Containers;
using Hosting.DockerClient.Serializer;
using LightResults;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.ObjectPool;
using Refit;
using static Google.Rpc.Context.AttributeContext.Types;

namespace Hosting.DockerClient.Services;

public interface IContainerService
{
    Task<ContainerStatResult?> GetStats(string containerId, CancellationToken cancellationToken);
    Task<Result<ContainerInspectResponse>> InspectAsync(string containerId, CancellationToken cancellationToken);
    Task<Result<IReadOnlyDictionary<string, ContainerResult>>> ListContainersAsync(ListContainersCommand command, CancellationToken cancellationToken = default);
    Task<Result> PatchAsync(PatchContainersCommand command, CancellationToken cancellationToken);
    Task<Result> DeleteAsync(DeleteContainersCommand command, CancellationToken cancellationToken = default);

    IAsyncEnumerable<string> StreamLogsAsync(string containerId, CancellationToken cancellationToken);
    IAsyncEnumerable<IReadOnlyDictionary<string, ContainerStatResult>> StreamContainerStatsAsync(int intervalMs, CancellationToken cancellationToken);
}

internal class ContainerService(IDockerClient dockerClient, IStreamService streamUtilService, ICacheService cacheService, ILogger<ContainerService> logger) : IContainerService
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

    public async Task<Result<ContainerInspectResponse>> InspectAsync(string containerId, CancellationToken cancellationToken)
    {
        try
        {
            return await dockerClient.ContainerInspect(containerId, true, cancellationToken);
        }
        catch (ApiException ex)
        {
            return ex.ToError<ContainerInspectResponse>();
        }
        catch (Exception ex)
        {
            return Result.Failure<ContainerInspectResponse>(ex.Message);
        }
    }

    public async Task<Result<IReadOnlyDictionary<string, ContainerResult>>> ListContainersAsync(ListContainersCommand command, CancellationToken cancellationToken = default)
    {
        string? filters = null;
        if (command.Filters?.Count > 0)
        {
            filters = JsonSerializer.Serialize(command.Filters, FilterJsonContext.Default.DictionaryStringBoolean);
        }

        ICollection<ContainerSummary> containerList;
        try
        {
            containerList = await dockerClient.ContainerList(
                command.All,
                command.Limit,
                command.Size,
                filters,
                cancellationToken).ConfigureAwait(false);
        }
        catch (ApiException ex)
        {
            return ex.ToError<IReadOnlyDictionary<string, ContainerResult>>();
        }

        var parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = 4,
            CancellationToken = cancellationToken
        };

        // Only process running containers
        var mappedContainers = containerList.Map();
        var runningContainers = mappedContainers.Where(s => s.State == ContainerSummaryState.Running).ToArray();

        await Parallel.ForAsync(0, runningContainers.Length, parallelOptions, async (i, token) =>
        {
            var container = runningContainers[i];
            var containerStat = await GetStats(container.Id, token);
            if (containerStat != null)
            {
                runningContainers[i] = container with { ContainerStat = containerStat };
            }
        });

        var runningById = runningContainers.ToDictionary(c => c.Id);
        var mappedContainersArray = mappedContainers.ToArray();

        for (int i = 0; i < mappedContainersArray.Length; i++)
        {
            if (runningById.TryGetValue(mappedContainersArray[i].Id, out var updated))
            {
                mappedContainersArray[i] = updated;
            }
        }

        var result = new Dictionary<string, ContainerResult>(mappedContainersArray.Length);
        foreach (var container in mappedContainersArray)
        {
            result[container.Id] = container;
        }

        return result;
    }

    public async Task<Result> PatchAsync(PatchContainersCommand command, CancellationToken cancellationToken)
    {
        return command.Action switch
        {
            ContainerAction.START => await Exec(Start, command.ContainersIds, cancellationToken),
            ContainerAction.STOP => await Exec(Stop, command.ContainersIds, cancellationToken),
            ContainerAction.PAUSE => await Exec(Pause, command.ContainersIds, cancellationToken),
            ContainerAction.RESTART => await Exec(Restart, command.ContainersIds, cancellationToken),
            ContainerAction.UNPAUSE => await Exec(UnPause, command.ContainersIds, cancellationToken),
            _ => throw new NotImplementedException()
        };

        static async Task<Result> Exec(Func<string, CancellationToken, Task> action, string[] ids, CancellationToken cancellationToken)
        {
            try
            {
                // Create tasks for each container action
                var tasks = ids.Select(id => action(id, cancellationToken));

                // Wait for all tasks to complete
                await Task.WhenAll(tasks);

                return Result.Success();
            }
            catch (ApiException ex)
            {
                return ex.ToError();
            }
            catch (Exception ex)
            {
                return Result.Failure(ex.Message);
            }
        }

        Task Start(string id, CancellationToken cancellationToken) => dockerClient.ContainerStart(id, "_", cancellationToken);

        Task Stop(string id, CancellationToken cancellationToken) => dockerClient.ContainerStop(id, "SIGTERM", 0, cancellationToken);

        Task Pause(string id, CancellationToken cancellationToken) => dockerClient.ContainerPause(id, cancellationToken);

        Task UnPause(string id, CancellationToken cancellationToken) => dockerClient.ContainerUnpause(id, cancellationToken);

        Task Restart(string id, CancellationToken cancellationToken) => dockerClient.ContainerRestart(id, "SIGINT", 0, cancellationToken);
    }

    public async Task<Result> DeleteAsync(DeleteContainersCommand command, CancellationToken cancellationToken = default)
    {
        try
        {
            var parallelOptions = new ParallelOptions
            {
                MaxDegreeOfParallelism = Environment.ProcessorCount,
                CancellationToken = cancellationToken
            };
            await Parallel.ForEachAsync(command.ContainersIds, parallelOptions,
                async (id, cancellationToken) =>
                {
                    await dockerClient.ContainerDelete(id, command.V, command.Force, command.Link, cancellationToken);
                });

            return Result.Success();
        }
        catch (ApiException ex)
        {
            return ex.ToError();
        }
        catch (Exception ex)
        {
            return Result.Failure(new InternalServerError(ex.Message));
        }
    }

    public async IAsyncEnumerable<IReadOnlyDictionary<string, ContainerStatResult>> StreamContainerStatsAsync(int intervalMs, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var snapshot in GetCurrentStatsSnapshotsAsync(cancellationToken))
        {
            yield return snapshot;
            await Task.Delay(TimeSpan.FromMilliseconds(intervalMs), cancellationToken);
        }
    }

    private async IAsyncEnumerable<IReadOnlyDictionary<string, ContainerStatResult>> GetCurrentStatsSnapshotsAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var dictPool = new DefaultObjectPool<Dictionary<string, ContainerStatResult>>(new DictionaryPooledPolicy());

        while (!cancellationToken.IsCancellationRequested)
        {
            Dictionary<string, ContainerStatResult>? result = null;
            IReadOnlyDictionary<string, ContainerStatResult> resultToYield;

            try
            {
                result = dictPool.Get();

                var containers = (await dockerClient.ContainerList(false, null, null, null, cancellationToken))
                    .Where(c => c.State == ContainerSummaryState.Running)
                    .ToArray();

                var statsResultsPool = ArrayPool<Result<ContainerStatResult>>.Shared;
                var statsResult = statsResultsPool.Rent(containers.Length);

                try
                {
                    await Parallel.ForAsync(0, containers.Length, new ParallelOptions
                    {
                        MaxDegreeOfParallelism = 4,
                        CancellationToken = cancellationToken
                    },
                    async (i, token) =>
                    {
                        var containerStat = await GetStats(containers[i].Id, token);
                        statsResult[i] = containerStat ?? Result.Failure<ContainerStatResult>(new InternalServerError("Stat missing"));
                    });

                    for (int i = 0; i < containers.Length; i++)
                    {
                        if (statsResult[i].IsSuccess(out var stat))
                        {
                            result[containers[i].Id] = stat;
                        }
                    }
                }
                finally
                {
                    statsResultsPool.Return(statsResult, clearArray: true);
                }

                resultToYield = new Dictionary<string, ContainerStatResult>(result);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error streaming container stats: {Message}", ex.Message);
                resultToYield = new Dictionary<string, ContainerStatResult>();
            }
            finally
            {
                if (result is not null)
                {
                    dictPool.Return(result);
                }
            }

            yield return resultToYield;
        }
    }

    public async IAsyncEnumerable<string> StreamLogsAsync(string containerId, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        
        // Detect and report early if there are no logs available for the given container
        var stream = dockerClient.ContainerLogs(
            id: containerId,
            follow: true,
            stdout: true,
            stderr: true,
            since: 0,
            until: 0,
            timestamps: true,
            tail: "50",
            cancellationToken: cancellationToken);

        var streamEnumerator = streamUtilService.MonitorStreamForMessagesAsync(stream, cancellationToken).GetAsyncEnumerator(cancellationToken);

        var timeout = Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);

        // Wait for first log or timeout
        if (await Task.WhenAny(streamEnumerator.MoveNextAsync().AsTask(), timeout) is Task<bool> firstResult && await firstResult)
        {
            yield return streamEnumerator.Current;
        }
        else
        {
            // No logs received in timeout window
            yield return "No logs available yet.";
        }

        // Continue streaming if more logs appear
        while (await streamEnumerator.MoveNextAsync())
        {
            yield return streamEnumerator.Current;
            await Task.Delay(50, cancellationToken);
        }  
    }

    private static bool IsValidNumber(double value) =>
       !double.IsNaN(value) && !double.IsInfinity(value);

}


file class DictionaryPooledPolicy : PooledObjectPolicy<Dictionary<string, ContainerStatResult>>
{
    public override Dictionary<string, ContainerStatResult> Create() => [];

    public override bool Return(Dictionary<string, ContainerStatResult> obj)
    {
        obj.Clear();
        return true;
    }
}