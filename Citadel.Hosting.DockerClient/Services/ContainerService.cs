using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Hosting.Common.ErrorTypes;
using Hosting.Common.ObjectPoolManager;
using Hosting.DockerClient.Extensions;
using Hosting.DockerClient.Mappers;
using Hosting.DockerClient.Models.Containers;
using Hosting.DockerClient.Serializer;
using LightResults;
using Microsoft.Extensions.Logging;
using Refit;

namespace Hosting.DockerClient.Services;

public interface IContainerService
{
    Task<ContainerStatResult?> GetStats(string containerId, CancellationToken cancellationToken);
    Task<Result<ContainerInspectResponse>> InspectAsync(string containerId, CancellationToken cancellationToken);
    Task<Result<IReadOnlyDictionary<string, ContainerResult>>> ListContainersAsync(ListContainersCommand command, CancellationToken cancellationToken = default);
    Task<Result> PatchAsync(PatchContainersCommand command, CancellationToken cancellationToken);
    Task<Result<string>> CreateAsync(CreateContainersCommand command, CancellationToken cancellationToken);
    Task<Result> DeleteAsync(DeleteContainersCommand command, CancellationToken cancellationToken = default);

    IAsyncEnumerable<ReadOnlyMemory<byte>> StreamLogsAsync(string containerId, CancellationToken cancellationToken);
    IAsyncEnumerable<PooledHandle<ContainerResult>> StreamContainerStatsAsync(string containerId, int intervalMs, CancellationToken cancellationToken);
    IAsyncEnumerable<PooledHandle<Dictionary<string, ContainerStatResult>>> StreamContainersStatsAsync(int intervalMs, CancellationToken cancellationToken);
}

internal class ContainerService(IDockerClient dockerClient, IStreamService streamUtilService, ICacheService cacheService, IObjectPoolManager objectPoolManager, ILogger<ContainerService> logger) : IContainerService
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(10);

    public async Task<ContainerStatResult?> GetStats(string containerId, CancellationToken cancellationToken)
    {
        try
        {
            var stat = await cacheService.GetOrCreateContainerStats(
                containerId,
                async ct =>
                {
                    var response = await dockerClient.ContainerStats(containerId, false, false, ct).ConfigureAwait(false);

                    var memoryCache = response.MemoryStats.Stats?.TryGetValue("cache", out var cacheObj) == true && cacheObj is ulong cacheVal ? cacheVal: 0UL;
                    var memoryActive = response.MemoryStats.Stats?.TryGetValue("rss", out var rssObj) == true && rssObj is ulong rssVal ? rssVal: 0UL;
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
                        memoryActive: IsValidNumber(memoryActive) ? memoryActive : 0,
                        memoryCache: IsValidNumber(memoryCache) ? memoryCache : 0,
                        memoryLimit: IsValidNumber(memoryLimit) ? memoryLimit : 0,
                        cpuUsage: IsValidNumber(cpuUsage) ? cpuUsage : 0,
                        rxBytes: IsValidNumber(rxBytes) ? rxBytes : 0,
                        txBytes: IsValidNumber(txBytes) ? txBytes : 0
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

        var result = new Dictionary<string, ContainerResult>(containerList.Count);
        var runningContainers = new List<ContainerResult>();

        foreach (var summary in containerList)
        {
            var containerResult = summary.Map();
            result.Add(containerResult.Id, containerResult);
            if (containerResult.State == ContainerSummaryState.Running)
            {
                runningContainers.Add(containerResult);
            }
        }

        var parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = 4,
            CancellationToken = cancellationToken
        };

        await Parallel.ForEachAsync(runningContainers, parallelOptions, async (container, token) =>
        {
            var containerStat = await GetStats(container.Id, token);
            if (containerStat != null)
            {
                container.AppendStats(containerStat);
            }
        });

        return result;
    }
    
    public async Task<Result<string>> CreateAsync(CreateContainersCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var body = command.MapToCreateContainerBody();
            var result = await dockerClient.ContainerCreate(name: command.Name, platform: string.Empty, body: body, cancellationToken);
            await dockerClient.ContainerStart(result.Id, "_", cancellationToken);
            await Task.Delay(500, cancellationToken);
            return result.Id;
        }
        catch (ApiException ex)
        {
            return ex.ToError<string>();
        }
        catch (Exception ex)
        {
            return Result.Failure<string>(ex.Message);
        }
    }

    public async Task<Result> PatchAsync(PatchContainersCommand command, CancellationToken cancellationToken)
    {
        return command.Action switch
        {
            ContainerAction.START => await Exec(Start, command.ContainerIds, cancellationToken),
            ContainerAction.STOP => await Exec(Stop, command.ContainerIds, cancellationToken),
            ContainerAction.PAUSE => await Exec(Pause, command.ContainerIds, cancellationToken),
            ContainerAction.RESTART => await Exec(Restart, command.ContainerIds, cancellationToken),
            ContainerAction.UNPAUSE => await Exec(UnPause, command.ContainerIds, cancellationToken),
            _ => throw new NotImplementedException()
        };

        static async Task<Result> Exec(Func<string, CancellationToken, Task> action, string[] ids, CancellationToken cancellationToken)
        {
            try
            {
                var tasks = new List<Task>(ids.Length);
                foreach (var id in ids)
                {
                    tasks.Add(action(id, cancellationToken));
                }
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
            await Parallel.ForEachAsync(command.ContainerIds, parallelOptions,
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

    public async IAsyncEnumerable<PooledHandle<ContainerResult>> StreamContainerStatsAsync(string containerId, int intervalMs, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var filters = objectPoolManager.Get<Dictionary<string, List<string>>>();

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var pooledContainer = objectPoolManager.GetPooled<ContainerResult>();
                var container = pooledContainer.Value;

                filters.Clear();
                filters["id"] = [containerId];

                try
                {
                    var containerList = await dockerClient.ContainerList(true, limit: null, size: null,
                        JsonSerializer.Serialize(filters, FilterJsonContext.Default.DictionaryStringListString), cancellationToken);
                    if (containerList is List<ContainerSummary> list && list.Count > 0)
                    {
                        ContainerMappers.Map(list[0], container, containerId);
                        var containerStat = await GetStats(containerId, cancellationToken);
                        if (containerStat != null)
                            container.AppendStats(containerStat);
                    }
                }
                catch (ApiException)
                {
                    yield break;
                }

                yield return pooledContainer;
                await Task.Delay(intervalMs, cancellationToken);
            }
        }
        finally
        {
            objectPoolManager.Return(filters);
        }
    }

    public async IAsyncEnumerable<PooledHandle<Dictionary<string, ContainerStatResult>>> StreamContainersStatsAsync(int intervalMs, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var snapshot in GetCurrentStatsSnapshotsAsync(cancellationToken))
        {
            yield return snapshot;
            await Task.Delay(intervalMs, cancellationToken);
        }
    }

    public async IAsyncEnumerable<ReadOnlyMemory<byte>> StreamLogsAsync(string containerId, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var streamTask = dockerClient.ContainerLogs(
            id: containerId,
            follow: true,
            stdout: true,
            stderr: true,
            since: 0,
            until: 0,
            timestamps: true,
            tail: "50",
            cancellationToken: cancellationToken);

        var enumerator = streamUtilService.MonitorStreamForBytesAsync(streamTask, cancellationToken).GetAsyncEnumerator(cancellationToken);

        var timeout = Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);

        if (await Task.WhenAny(enumerator.MoveNextAsync().AsTask(), timeout) is Task<bool> firstResult && await firstResult)
        {
            yield return enumerator.Current; // yield the first log bytes directly
        }
        else
        {
            yield return Encoding.UTF8.GetBytes("No logs available yet.");
        }

        while (await enumerator.MoveNextAsync())
        {
            yield return enumerator.Current; // yield subsequent bytes directly
            await Task.Delay(50, cancellationToken);
        }
    }

    private async IAsyncEnumerable<PooledHandle<Dictionary<string, ContainerStatResult>>> GetCurrentStatsSnapshotsAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var containerPool = ArrayPool<ContainerSummary>.Shared;
        var statsResultsPool = ArrayPool<Result<ContainerStatResult>>.Shared;

        while (!cancellationToken.IsCancellationRequested)
        {
            var pooled = objectPoolManager.GetPooled<Dictionary<string, ContainerStatResult>>();
            var dict = pooled.Value;
            dict.Clear();

            var containerList = await dockerClient.ContainerList(false, null, null, null, cancellationToken);
            var containers = containerPool.Rent(containerList.Count);
            var containerCount = 0;

            foreach (var container in containerList)
            {
                if (container.State == ContainerSummaryState.Running)
                {
                    containers[containerCount++] = container;
                }
            }

            if (containerCount == 0)
            {
                containerPool.Return(containers, clearArray: true);
                yield return pooled;
                continue;
            }

            var statsResult = statsResultsPool.Rent(containerCount);

            try
            {
                await Parallel.ForAsync(0, containerCount, new ParallelOptions() { MaxDegreeOfParallelism = 4, CancellationToken = cancellationToken },
                    async (i, token) =>
                    {
                        var containerStat = await GetStats(containers[i].Id, token);
                        statsResult[i] = containerStat ?? Result.Failure<ContainerStatResult>(new InternalServerError("Stat missing"));
                    });

                for (int i = 0; i < containerCount; i++)
                {
                    if (statsResult[i].IsSuccess(out var stat))
                    {
                        dict.Add(containers[i].Id, stat);
                    }
                }
            }
            finally
            {
                containerPool.Return(containers, clearArray: true);
                statsResultsPool.Return(statsResult, clearArray: true);
            }

            yield return pooled;
        }
    }

    private static bool IsValidNumber(double value) =>
       !double.IsNaN(value) && !double.IsInfinity(value);

}