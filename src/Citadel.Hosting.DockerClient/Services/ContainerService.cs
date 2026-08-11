using Hosting.Common.ErrorTypes;
using Hosting.DockerClient.Extensions;
using Hosting.DockerClient.Mappers;
using Hosting.DockerClient.Models.Containers;
using Hosting.DockerClient.Serializer;
using LightResults;
using Microsoft.Extensions.Logging;
using Refit;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Hosting.DockerClient.Services;

public interface IContainerService
{
    Task<ContainerStatResult?> GetStats(string containerId, CancellationToken cancellationToken);
    Task<Result<ContainerInspectResponse>> InspectAsync(string containerId, CancellationToken cancellationToken);
    Task<Result<IReadOnlyDictionary<string, ContainerResult>>> ListContainersAsync(ListContainersCommand command, CancellationToken cancellationToken = default);
    Task<Result> PatchAsync(PatchContainersCommand command, CancellationToken cancellationToken);
    Task<Result<string>> CreateAsync(CreateContainersCommand command, CancellationToken cancellationToken);
    Task<Result> DeleteAsync(DeleteContainersCommand command, CancellationToken cancellationToken = default);
    Task<Result<IExecSession>> ExecAsync(string containerId, string[] cmd, CancellationToken cancellationToken);
    Task<Result<BinaryExecSession>> ExecBinaryAsync(BinaryExecCommand command, CancellationToken cancellationToken);

    IAsyncEnumerable<ReadOnlyMemory<byte>> StreamLogsAsync(
        string containerId,
        CancellationToken cancellationToken,
        bool follow = true,
        int tail = 100);
    IAsyncEnumerable<ContainerResult> StreamContainerStatsAsync(string containerId, int intervalMs, CancellationToken cancellationToken);
    IAsyncEnumerable<Dictionary<string, ContainerStatResult>> StreamContainersStatsAsync(int intervalMs, CancellationToken cancellationToken);
}

internal class ContainerService(IDockerClient dockerClient, IStreamService streamUtilService, ICacheService cacheService, IDockerConnection dockerConnection, ILogger<ContainerService> logger) : IContainerService
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(6);

    public async Task<ContainerStatResult?> GetStats(string containerId, CancellationToken cancellationToken)
    {
        return await cacheService.GetOrCreate(
            containerId,
            async ct =>
            {
                ContainerStatResult result;

                try
                {
                    var response = await dockerClient.ContainerStats(containerId, false, false, ct).ConfigureAwait(false);

                    if (response == null)
                        return ContainerStatResult.Empty;

                    var memoryActive = CalculateMemoryUsageWithoutCache(response);
                    var memoryCache = CalculateMemoryCache(response);
                    var memoryLimit = response.MemoryStats?.Limit ?? 0UL;

                    var cpuUsage = CalculateCpuUsage(response);
                    var (rxBytes, txBytes) = AggregateNetworkStats(response);

                    result = new ContainerStatResult(
                        MemoryActive: SafeCast(memoryActive),
                        MemoryCache: SafeCast(memoryCache),
                        MemoryLimit: SafeCast(memoryLimit),
                        CpuUsage: SafeCast(cpuUsage),
                        RxBytes: SafeCast(rxBytes),
                        TxBytes: SafeCast(txBytes)
                    );
                }
                catch (ApiException apiEx)
                {
                    if (apiEx.StatusCode == System.Net.HttpStatusCode.NotFound)
                    {
                        cacheService.Remove(containerId);
                    }
                    
                    return ContainerStatResult.Empty;
                }

                return result;
            },
            CacheDuration,
            cancellationToken);
    }

    internal static ulong CalculateMemoryUsageWithoutCache(ContainerStatsResponse response)
    {
        var memoryStats = response.MemoryStats;
        if (memoryStats is null)
            return 0UL;

        if (memoryStats.Usage is not ulong usage)
            return memoryStats.Privateworkingset ?? 0UL;

        // Match `docker stats`: cgroup v1 exposes the hierarchical counter,
        // while cgroup v2 exposes inactive_file directly.
        if (TryGetMemoryValue(memoryStats, "total_inactive_file", out var inactiveFileV1) &&
            inactiveFileV1 < usage)
        {
            return usage - inactiveFileV1;
        }

        if (TryGetMemoryValue(memoryStats, "inactive_file", out var inactiveFileV2) &&
            inactiveFileV2 < usage)
        {
            return usage - inactiveFileV2;
        }

        return usage;
    }

    internal static ulong CalculateMemoryCache(ContainerStatsResponse response)
    {
        var memoryStats = response.MemoryStats;
        if (memoryStats is null)
            return 0UL;

        return TryGetMemoryValue(memoryStats, "cache", out var cacheV1)
            ? cacheV1
            : TryGetMemoryValue(memoryStats, "file", out var cacheV2)
                ? cacheV2
                : 0UL;
    }

    private static bool TryGetMemoryValue(ContainerMemoryStats memoryStats, string key, out ulong value)
    {
        if (memoryStats.Stats?.TryGetValue(key, out var rawValue) == true && rawValue is ulong parsedValue)
        {
            value = parsedValue;
            return true;
        }

        value = 0UL;
        return false;
    }

    internal static double CalculateCpuUsage(ContainerStatsResponse response)
    {
        var cpuStats = response.CpuStats;
        var previousCpuStats = response.PrecpuStats;
        if (cpuStats?.CpuUsage is null || previousCpuStats?.CpuUsage is null)
            return 0.0;

        var currentCpuUsage = cpuStats.CpuUsage.TotalUsage ?? 0UL;
        var previousCpuUsage = previousCpuStats.CpuUsage.TotalUsage ?? 0UL;
        var currentSystemCpuUsage = cpuStats.SystemCpuUsage ?? 0UL;
        var previousSystemCpuUsage = previousCpuStats.SystemCpuUsage ?? 0UL;

        if (currentCpuUsage <= previousCpuUsage || currentSystemCpuUsage <= previousSystemCpuUsage)
            return 0.0;

        var cpuDelta = currentCpuUsage - previousCpuUsage;
        var systemCpuDelta = currentSystemCpuUsage - previousSystemCpuUsage;
        var numberCpus = cpuStats.OnlineCpus.GetValueOrDefault();
        if (numberCpus <= 0)
            numberCpus = cpuStats.CpuUsage.PercpuUsage?.Count ?? 1;
        if (numberCpus <= 0)
            numberCpus = 1;
        
        return Math.Round(((double)cpuDelta / systemCpuDelta) * numberCpus * 100.0, 2);
    }

    private static (long RxBytes, long TxBytes) AggregateNetworkStats(ContainerStatsResponse response)
    {
        long rx = 0, tx = 0;

        if (response.Networks is not null)
        {
            foreach (var network in response.Networks.Values)
            {
                rx += network.RxBytes;
                tx += network.TxBytes;
            }
        }

        return (rx, tx);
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
            filters = JsonSerializer.Serialize(command.Filters, FilterJsonContext.Default.DictionaryStringIDictionaryStringBoolean);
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

        var result = new ConcurrentDictionary<string, ContainerResult>(concurrencyLevel: 4, capacity: containerList.Count);

        var runningContainerIds = new List<string>(containerList.Count);

        foreach (var summary in containerList)
        {
            var containerResult = summary.Map();
            result.TryAdd(containerResult.Id, containerResult);

            if (containerResult.State == ContainerSummaryState.Running)
            {
                runningContainerIds.Add(containerResult.Id);
            }
        }

        await Parallel.ForEachAsync(
            runningContainerIds,
            new ParallelOptions
            {
                MaxDegreeOfParallelism = 4,
                CancellationToken = cancellationToken
            },
            async (containerId, token) =>
                await FetchAndApplyStatsAsync(containerId, result, token).ConfigureAwait(false));

        return result;
    }

    private async Task FetchAndApplyStatsAsync(string containerId, ConcurrentDictionary<string, ContainerResult> containers, CancellationToken cancellationToken)
    {
        var containerStat = await GetStats(containerId, cancellationToken).ConfigureAwait(false);
        if (containerStat is null)
        {
            return;
        }

        if (containers.TryGetValue(containerId, out var existingContainer))
        {
            containers[containerId] = existingContainer with { ContainerStat = containerStat };
        }
    }

    public async Task<Result<string>> CreateAsync(CreateContainersCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var body = command.MapToCreateContainerBody();
            var result = await dockerClient.ContainerCreate(name: command.Name, platform: string.Empty, body: body, cancellationToken);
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
        var results = await Exec(command.Action, command.ContainerIds, cancellationToken);

        // Filter for failures
        var failures = results.Where(r => !r.IsSuccess).ToList();

        if (failures.Count > 0)
        {
            var errorDetails = string.Join(" | ", failures.Select(f => $"{f.Id[..8]}: {f.Error}"));

            // If some succeeded and some failed, you might still want to return Result.Success 
            // but with a warning message, depending on how your 'Result' class is built.
            // Otherwise, returning Failure with details is the safest way to alert the user.
            return Result.Failure($"Failed ({failures.Count}/{command.ContainerIds.Length}): {errorDetails}");
        }

        return Result.Success();
    }

    private async Task<IEnumerable<OperationResult>> Exec(ContainerAction action, string[] ids, CancellationToken ct)
    {
        var results = new ConcurrentBag<OperationResult>();

        await Parallel.ForEachAsync(
            ids,
            new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount * 2, 16),
                CancellationToken = ct
            },
            async (id, token) =>
            {
                try
                {
                    await (action switch
                    {
                        ContainerAction.START => dockerClient.ContainerStart(id, null, token),
                        ContainerAction.STOP => dockerClient.ContainerStop(id, "SIGTERM", 10, token),
                        ContainerAction.PAUSE => dockerClient.ContainerPause(id, token),
                        ContainerAction.UNPAUSE => dockerClient.ContainerUnpause(id, token),
                        ContainerAction.RESTART => dockerClient.ContainerRestart(id, "SIGINT", 5, token),
                        _ => throw new NotImplementedException($"Action {action} not implemented.")
                    });

                    results.Add(new OperationResult(id, true, null));
                }
                catch (ApiException ex)
                {
                    results.Add(IsAlreadyInDesiredState(action, ex.StatusCode)
                        ? new OperationResult(id, true, null)
                        : new OperationResult(id, false, GetDockerErrorMessage(ex)));
                }
                catch (Exception)
                {
                    results.Add(new OperationResult(id, false, "Internal Error"));
                }
            });

        return results;
    }

    private static string GetDockerErrorMessage(ApiException exception)
        => exception.ToError().IsFailure(out var error)
            ? error.Message
            : exception.Message;

    internal static bool IsAlreadyInDesiredState(ContainerAction action, System.Net.HttpStatusCode statusCode)
        => statusCode == System.Net.HttpStatusCode.NotModified &&
           action is ContainerAction.START or ContainerAction.STOP;

    private record OperationResult(string Id, bool IsSuccess, string? Error);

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

    public async IAsyncEnumerable<ContainerResult> StreamContainerStatsAsync(string containerId, int intervalMs, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var filters = new Dictionary<string, List<string>>
        {
            ["id"] = [containerId]
        };

        while (!cancellationToken.IsCancellationRequested)
        {
            var container = await TryGetContainerAsync(containerId, filters, cancellationToken);
            if (container is not null)
            {
                var stats = await GetStats(containerId, cancellationToken);
                if (stats is not null)
                    container = container with { ContainerStat = stats };

                yield return container;
            }

            try
            {
                await Task.Delay(intervalMs, cancellationToken);
            }
            catch (TaskCanceledException)
            {
                yield break;
            }
        }
    }

    private async Task<ContainerResult?> TryGetContainerAsync(string containerId, Dictionary<string, List<string>> filters, CancellationToken cancellationToken)
    {
        try
        {
            var containerList = await dockerClient.ContainerList(
                all: true,
                limit: null,
                size: null,
                filters: JsonSerializer.Serialize(filters, FilterJsonContext.Default.DictionaryStringListString),
                cancellationToken: cancellationToken);

            if (containerList is List<ContainerSummary> list && list.Count > 0)
                return ContainerMappers.Map(list[0]);
        }
        catch (ApiException)
        {
            // swallow and stop streaming
        }

        return null;
    }

    public async IAsyncEnumerable<Dictionary<string, ContainerStatResult>> StreamContainersStatsAsync(int intervalMs, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var snapshot in GetCurrentStatsSnapshotsAsync(cancellationToken))
        {
            yield return snapshot;
            await Task.Delay(intervalMs, cancellationToken);
        }
    }

    public async IAsyncEnumerable<ReadOnlyMemory<byte>> StreamLogsAsync(
        string containerId,
        [EnumeratorCancellation] CancellationToken cancellationToken,
        bool follow = true,
        int tail = 100)
    {
        var streamTask = dockerClient.ContainerLogs(
            id: containerId,
            follow: follow,
            stdout: true,
            stderr: true,
            since: 0,
            until: 0,
            timestamps: true,
            tail: Math.Clamp(tail, 1, 10_000).ToString(System.Globalization.CultureInfo.InvariantCulture),
            cancellationToken: cancellationToken);

        await foreach (var snapshot in streamUtilService.MonitorStreamForBytesAsync(streamTask, cancellationToken))
        {
            yield return snapshot;
        }
    }

    public async Task<Result<IExecSession>> ExecAsync(string containerId, string[] cmd, CancellationToken cancellationToken)
    {
        try
        {
            var config = new ExecConfig
            {
                Tty = true,
                AttachStdin = true,
                AttachStdout = true,
                AttachStderr = true,
                Cmd = cmd
            };

            var start = new ExecStartConfig
            {
                Tty = true,
                Detach = false
            };

            var exec = await dockerClient.ContainerExec(containerId, config, cancellationToken);

            var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(start, ContainersContext.Default.ExecStartConfig);
            var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"http://localhost/exec/{exec.Id}/start"))
            {
                Content = new ByteArrayContent(payloadBytes)
            };
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            request.Content.Headers.ContentLength = payloadBytes.Length;
            request.Headers.Connection.Add("Upgrade");
            request.Headers.Upgrade.Add(new ProductHeaderValue("tcp"));

            var stream = await dockerConnection.OpenHijackedStreamAsync(request, cancellationToken).ConfigureAwait(false);

            async Task Resize(int cols, int rows, CancellationToken ct)
            {
                try
                {
                    await dockerClient.ExecResize(exec.Id, rows, cols, ct);
                }
                catch (ApiException ex)
                {
                    logger.LogWarning(ex, "Exec resize failed for container {ContainerId}", containerId);
                }
                catch (OperationCanceledException){ }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Exec resize failed for container {ContainerId}", containerId);
                }
            }

            return new ExecSession(stream, Resize);
        }
        catch (ApiException ex)
        {
            return ex.ToError<IExecSession>();
        }
        catch (Exception ex)
        {
            return Result.Failure<IExecSession>(ex.Message);
        }
    }

    public async Task<Result<BinaryExecSession>> ExecBinaryAsync(BinaryExecCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var config = new ExecConfig
            {
                Tty = command.Tty,
                AttachStdin = false,
                AttachStdout = command.AttachStdout,
                AttachStderr = command.AttachStderr,
                Cmd = command.Command.ToArray(),
                Env = command.Environment?.Select(kvp => $"{kvp.Key}={kvp.Value}").ToArray(),
                Privileged = false
            };

            var start = new ExecStartConfig
            {
                Tty = command.Tty,
                Detach = false
            };

            var exec = await dockerClient.ContainerExec(command.ContainerId, config, cancellationToken);

            var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(start, ContainersContext.Default.ExecStartConfig);
            var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"http://localhost/exec/{exec.Id}/start"))
            {
                Content = new ByteArrayContent(payloadBytes)
            };
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            request.Content.Headers.ContentLength = payloadBytes.Length;
            request.Headers.Connection.Add("Upgrade");
            request.Headers.Upgrade.Add(new ProductHeaderValue("tcp"));

            var stream = await dockerConnection.OpenHijackedStreamAsync(request, cancellationToken).ConfigureAwait(false);

            return new BinaryExecSession
            {
                Output = command.Tty
                    ? ReadRawBinaryStreamAsync(stream, cancellationToken)
                    : ReadMultiplexedBinaryStreamAsync(stream, cancellationToken),
                GetExitCodeAsync = async ct =>
                {
                    var inspection = await dockerClient.ExecInspect(exec.Id, ct).ConfigureAwait(false);
                    return inspection.ExitCode;
                },
                CleanupAsync = stream.DisposeAsync
            };
        }
        catch (ApiException ex)
        {
            return ex.ToError<BinaryExecSession>();
        }
        catch (Exception ex)
        {
            return Result.Failure<BinaryExecSession>(ex.Message);
        }
    }

    private async IAsyncEnumerable<Dictionary<string, ContainerStatResult>> GetCurrentStatsSnapshotsAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var results = new Dictionary<string, ContainerStatResult>();
        var concurrentResults = new ConcurrentDictionary<string, ContainerStatResult>();

        while (!cancellationToken.IsCancellationRequested)
        {
            results.Clear();
            concurrentResults.Clear();

            var containers = await dockerClient.ContainerList(
                all: false,
                limit: null,
                size: null,
                filters: null,
                cancellationToken);

            var runningContainers = containers.Count == 0
                ? []
                : containers.Where(c => c.State == ContainerSummaryState.Running);

            if (!runningContainers.Any())
            {
                yield return [];
                continue;
            }

            await Parallel.ForEachAsync(
                runningContainers,
                new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellationToken },
                async (container, token) =>
                {
                    try
                    {
                        var stat = await GetStats(container.Id, token).ConfigureAwait(false);
                        if (stat is not null)
                        {
                            concurrentResults[container.Id] = stat.Value;
                        }
                        else
                        {
                            logger.LogWarning("Stats missing for container {ContainerId}", container.Id);
                        }
                    }
                    catch (Exception ex)
                    {
                        logger.LogError(ex, "Failed to get stats for container {ContainerId}", container.Id);
                    }
                });

            foreach (var kv in concurrentResults)
                results[kv.Key] = kv.Value;

            yield return results;
        }
    }

    private static async IAsyncEnumerable<BinaryExecChunk> ReadRawBinaryStreamAsync(
        Stream stream,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var buffer = new byte[81920];
        while (true)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
                yield break;

            yield return new BinaryExecChunk(BinaryExecStream.Stdout, buffer.AsMemory(0, read).ToArray());
        }
    }

    private static async IAsyncEnumerable<BinaryExecChunk> ReadMultiplexedBinaryStreamAsync(
        Stream stream,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var header = new byte[8];
        while (true)
        {
            var headerRead = await ReadExactOrEndAsync(stream, header, cancellationToken).ConfigureAwait(false);
            if (headerRead == 0)
                yield break;

            if (headerRead < header.Length)
                throw new InvalidDataException("Docker exec stream ended with a partial frame header.");

            var payloadLength = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(4, 4));
            if (payloadLength < 0)
                throw new InvalidDataException("Docker exec stream returned a negative frame length.");

            if (payloadLength == 0)
                continue;

            var payload = new byte[payloadLength];
            var payloadRead = await ReadExactOrEndAsync(stream, payload, cancellationToken).ConfigureAwait(false);
            if (payloadRead < payloadLength)
                throw new InvalidDataException("Docker exec stream ended with a partial frame payload.");

            var streamType = header[0] == 2
                ? BinaryExecStream.Stderr
                : BinaryExecStream.Stdout;

            yield return new BinaryExecChunk(streamType, payload);
        }
    }

    private static async Task<int> ReadExactOrEndAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(total, buffer.Length - total), cancellationToken).ConfigureAwait(false);
            if (read == 0)
                return total;

            total += read;
        }

        return total;
    }

    private static T SafeCast<T>(T value) where T : INumber<T> =>
        IsValidNumber(value) ? value : T.Zero;

    private static bool IsValidNumber<T>(T value) where T : INumber<T> =>
        !T.IsNaN(value) && !T.IsInfinity(value);
}
