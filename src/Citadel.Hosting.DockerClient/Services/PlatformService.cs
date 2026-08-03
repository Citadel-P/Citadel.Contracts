using System.Runtime.CompilerServices;
using Hosting.Common;
using Hosting.Common.ErrorTypes;
using Hosting.DockerClient.Extensions;
using Hosting.DockerClient.Mappers;
using Hosting.DockerClient.Models.Platforms;
using LightResults;
using Microsoft.Extensions.Logging;
using Refit;

namespace Hosting.DockerClient.Services;

public interface IPlatformService
{
    Task<Result<HealthCheckResult>> HealthCheck(CancellationToken cancellationToken);
    Task<Result<string>> GetDockerId(CancellationToken cancellationToken);
    Task<Result<string>> GetDockerVersion(CancellationToken cancellationToken);
    Task<Result<PlatformInfoResult>> GetPlatformInfo(CancellationToken cancellationToken);
    Task<Result<PlatformPruneResult>> PruneAsync(DockerPruneResource resource, CancellationToken cancellationToken);

    IAsyncEnumerable<PlatformStreamResult> StreamPlatformStatsAsync(int intervalMs, CancellationToken cancellationToken);
}

internal class PlatformService(
    IDockerClient dockerClient,
    DockerApiVersionState dockerApiVersionState,
    IContainerService containerService,
    IHostDiskUsageProvider hostDiskUsageProvider,
    IDockerStorageUsageProvider dockerStorageUsageProvider,
    ILogger<PlatformService> logger) : IPlatformService
{
    private const string EmptyFiltersJson = "{}";
    private const string RunningTasksFiltersJson = "{\"desired-state\":[\"running\"]}";
    private const string UnusedImagesFiltersJson = "{\"dangling\":[\"false\"]}";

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

    public async Task<Result<string>> GetDockerVersion(CancellationToken cancellationToken)
    {
        try
        {
            await dockerClient.SystemPing(cancellationToken);
            var version = await dockerClient.SystemVersion(cancellationToken);
            return version.Version ?? string.Empty;
        }
        catch (ApiException ex)
        {
            return ex.ToError<string>();
        }
        catch (Exception ex)
        {
            return Result.Failure<string>(new InternalServerError(ex.Message));
        }
    }

    public async Task<Result<string>> GetDockerId(CancellationToken cancellationToken)
    {
        try
        {
            var info = await dockerClient.SystemInfo(cancellationToken);
            return info.ID ?? string.Empty;
        }
        catch (ApiException ex)
        {
            return ex.ToError<string>();
        }
        catch (Exception ex)
        {
            return Result.Failure<string>(
                new InternalServerError(ex.Message));
        }
    }

    public Task<Result<PlatformInfoResult>> GetPlatformInfo(CancellationToken cancellationToken)
        => GetPlatformInfo(cancellationToken, includeAgentRuntimeImage: true);

    private async Task<Result<PlatformInfoResult>> GetPlatformInfo(
        CancellationToken cancellationToken,
        bool includeAgentRuntimeImage)
    {
        try
        {
            var sysInfo = await dockerClient.SystemInfo(cancellationToken);
            dockerApiVersionState.ObserveDaemon(sysInfo.ID);

            Swarm? swarm = null;
            if (includeAgentRuntimeImage
                && sysInfo.Swarm?.LocalNodeState == LocalNodeState.Active
                && sysInfo.Swarm.ControlAvailable == true)
            {
                swarm = await dockerClient.SwarmInspect(cancellationToken);
            }

            var serviceCountTask = swarm is null
                ? Task.FromResult<long?>(null)
                : TryGetSwarmCountAsync(
                    ct => dockerClient.ServiceList(EmptyFiltersJson, status: null, cancellationToken: ct),
                    "services",
                    cancellationToken);
            var runningTaskCountTask = swarm is null
                ? Task.FromResult<long?>(null)
                : TryGetSwarmCountAsync(
                    ct => dockerClient.TaskList(RunningTasksFiltersJson, cancellationToken: ct),
                    "running tasks",
                    cancellationToken,
                    task => task.Status?.State == TaskState.Running);
            var networksTsk = dockerClient.NetworkList(null, cancellationToken);
            var volumesTsk = dockerClient.VolumeList(null, cancellationToken);
            var cpuCount = Math.Max(1, sysInfo.NCPU ?? 1);
            var statsTsk = GetSystemStats(sysInfo.MemTotal ?? 0, cpuCount, cancellationToken);
            var agentRuntimeImageTsk = includeAgentRuntimeImage
                ? ResolveAgentRuntimeImageAsync(cancellationToken)
                : Task.FromResult<string?>(null);
            var storageUsageTask = dockerStorageUsageProvider.GetAsync(cancellationToken);

            var stats = await statsTsk;
            var networks = await networksTsk;
            var volumes = await volumesTsk;
            var agentRuntimeImage = await agentRuntimeImageTsk;
            var storageUsage = await storageUsageTask;
            var serviceCount = await serviceCountTask;
            var runningTaskCount = await runningTaskCountTask;
            var disk = hostDiskUsageProvider.Read(sysInfo.DockerRootDir);
            var version = dockerApiVersionState.Current;
            if (version is null)
            {
                return Result.Failure<PlatformInfoResult>(new InternalServerError(
                    "Docker API version negotiation did not complete."));
            }

            var message = sysInfo.Map(
                version.NegotiatedVersion,
                version.DaemonMinimumVersion,
                swarm,
                serviceCount,
                runningTaskCount) with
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
                    ContainersStopped: stats.ContainersStopped,
                    DiskUsedBytes: disk?.UsedBytes,
                    DiskTotalBytes: disk?.TotalBytes,
                    DiskUsage: disk?.UsagePercent),
                AgentRuntimeImage = agentRuntimeImage,
                ImageUsedBytes = storageUsage.ImageUsedBytes,
                VolumeUsedBytes = storageUsage.VolumeUsedBytes
            };

            return message;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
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

    private async Task<long?> TryGetSwarmCountAsync<T>(
        Func<CancellationToken, Task<ICollection<T>>> getItems,
        string resourceName,
        CancellationToken cancellationToken,
        Func<T, bool>? isCounted = null)
    {
        try
        {
            var items = await getItems(cancellationToken);
            return isCounted is null ? items.Count : items.LongCount(isCounted);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not read Swarm {ResourceName} for the platform summary", resourceName);
            return null;
        }
    }

    public async Task<Result<PlatformPruneResult>> PruneAsync(DockerPruneResource resource, CancellationToken cancellationToken)
    {
        try
        {
            return resource switch
            {
                DockerPruneResource.All => await PruneAllAsync(cancellationToken),
                DockerPruneResource.Volume => Map(await dockerClient.VolumePrune(EmptyFiltersJson, cancellationToken), DockerPruneResource.Volume),
                DockerPruneResource.Network => Map(await dockerClient.NetworkPrune(EmptyFiltersJson, cancellationToken), DockerPruneResource.Network),
                DockerPruneResource.Image => Map(await dockerClient.ImagePrune(UnusedImagesFiltersJson, cancellationToken), DockerPruneResource.Image),
                DockerPruneResource.Build => Map(await dockerClient.BuildPrune(
                    keep_storage: null,
                    reserved_space: null,
                    max_used_space: null,
                    min_free_space: null,
                    all: true,
                    filters: EmptyFiltersJson,
                    cancellationToken), DockerPruneResource.Build),
                _ => Result.Failure<PlatformPruneResult>(new BadRequestError($"Prune resource '{resource}' is not supported."))
            };
        }
        catch (ApiException ex)
        {
            return ex.ToError<PlatformPruneResult>();
        }
        catch (Exception ex)
        {
            return Result.Failure<PlatformPruneResult>(new InternalServerError(ex.Message));
        }
    }

    private async Task<string?> ResolveAgentRuntimeImageAsync(CancellationToken cancellationToken)
    {
        var containerId = Environment.MachineName;
        if (string.IsNullOrWhiteSpace(containerId))
            return null;

        var containerResult = await containerService.InspectAsync(containerId, cancellationToken).ConfigureAwait(false);
        if (!containerResult.IsSuccess(out var container))
            return null;

        var image = string.IsNullOrWhiteSpace(container.Config?.Image)
            ? container.Image
            : container.Config.Image;

        return string.IsNullOrWhiteSpace(image) ? null : image.Trim();
    }

    private async Task<PlatformPruneResult> PruneAllAsync(CancellationToken cancellationToken)
    {
        var volumeResult = Map(await dockerClient.VolumePrune(EmptyFiltersJson, cancellationToken), DockerPruneResource.Volume);
        var networkResult = Map(await dockerClient.NetworkPrune(EmptyFiltersJson, cancellationToken), DockerPruneResource.Network);
        var imageResult = Map(await dockerClient.ImagePrune(UnusedImagesFiltersJson, cancellationToken), DockerPruneResource.Image);
        var buildResult = Map(await dockerClient.BuildPrune(
            keep_storage: null,
            reserved_space: null,
            max_used_space: null,
            min_free_space: null,
            all: true,
            filters: EmptyFiltersJson,
            cancellationToken), DockerPruneResource.Build);

        return PlatformPruneResult.Combine(DockerPruneResource.All, [volumeResult, networkResult, imageResult, buildResult]);
    }

    private static PlatformPruneResult Map(VolumePruneResponse response, DockerPruneResource resource)
        => PlatformPruneResult.Empty(resource) with
        {
            SpaceReclaimed = response.SpaceReclaimed ?? 0,
            VolumesDeleted = [.. response.VolumesDeleted ?? []]
        };

    private static PlatformPruneResult Map(NetworkPruneResponse response, DockerPruneResource resource)
        => PlatformPruneResult.Empty(resource) with
        {
            NetworksDeleted = [.. response.NetworksDeleted ?? []]
        };

    private static PlatformPruneResult Map(ImagePruneResponse response, DockerPruneResource resource)
        => PlatformPruneResult.Empty(resource) with
        {
            SpaceReclaimed = response.SpaceReclaimed ?? 0,
            ImagesDeleted = MapImagesDeleted(response.ImagesDeleted)
        };

    private static PlatformPruneResult Map(BuildPruneResponse response, DockerPruneResource resource)
        => PlatformPruneResult.Empty(resource) with
        {
            SpaceReclaimed = response.SpaceReclaimed ?? 0,
            BuildCacheDeleted = [.. response.CachesDeleted ?? []]
        };

    private static IReadOnlyList<string> MapImagesDeleted(IEnumerable<ImageDeleteResponseItem>? items)
    {
        var deleted = new List<string>();
        foreach (var item in items ?? [])
        {
            if (!string.IsNullOrWhiteSpace(item.Deleted))
            {
                deleted.Add(item.Deleted);
            }

            if (!string.IsNullOrWhiteSpace(item.Untagged))
            {
                deleted.Add(item.Untagged);
            }
        }

        return deleted;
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
            var platform = await GetPlatformInfo(cancellationToken, includeAgentRuntimeImage: false);
            if (platform.IsSuccess(out var platformInfo))
            {
                yield return platformInfo.Map();
            }

            await Task.Delay(TimeSpan.FromMilliseconds(intervalMs), cancellationToken);
        }
    }
}
