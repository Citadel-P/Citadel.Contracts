using Microsoft.Extensions.Logging;

namespace Hosting.DockerClient.Services;

internal interface IDockerStorageUsageProvider
{
    ValueTask<DockerStorageUsage> GetAsync(CancellationToken cancellationToken);
}

internal sealed record DockerStorageUsage(long? ImageUsedBytes, long? VolumeUsedBytes);

internal sealed class DockerStorageUsageProvider : IDockerStorageUsageProvider
{
    internal static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(1);

    private readonly IDockerClient _dockerClient;
    private readonly ILogger<DockerStorageUsageProvider> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private DockerStorageUsage? _cachedUsage;
    private long _refreshAfterUtcTicks;

    public DockerStorageUsageProvider(
        IDockerClient dockerClient,
        ILogger<DockerStorageUsageProvider> logger)
        : this(dockerClient, logger, TimeProvider.System)
    {
    }

    internal DockerStorageUsageProvider(
        IDockerClient dockerClient,
        ILogger<DockerStorageUsageProvider> logger,
        TimeProvider timeProvider)
    {
        _dockerClient = dockerClient;
        _logger = logger;
        _timeProvider = timeProvider;
    }

    public async ValueTask<DockerStorageUsage> GetAsync(CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow();
        var cached = _cachedUsage;
        if (cached is not null && now.UtcTicks < Volatile.Read(ref _refreshAfterUtcTicks))
        {
            return cached;
        }

        await _refreshLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            now = _timeProvider.GetUtcNow();
            cached = _cachedUsage;
            if (cached is not null && now.UtcTicks < Volatile.Read(ref _refreshAfterUtcTicks))
            {
                return cached;
            }

            try
            {
                var response = await _dockerClient
                    .SystemDataUsage([Anonymous.Image, Anonymous.Volume], cancellationToken)
                    .ConfigureAwait(false);

                cached = Map(response);
                _cachedUsage = cached;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Unable to read Docker image and volume disk usage");
                cached ??= new DockerStorageUsage(null, null);
                _cachedUsage = cached;
            }

            Volatile.Write(ref _refreshAfterUtcTicks, now.Add(RefreshInterval).UtcTicks);
            return cached;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    internal static DockerStorageUsage Map(SystemDataUsageResponse response)
    {
        var imageUsedBytes = response.LayersSize is >= 0 ? response.LayersSize : null;
        var volumeUsedBytes = SumKnownVolumeUsage(response.Volumes);
        return new DockerStorageUsage(imageUsedBytes, volumeUsedBytes);
    }

    private static long? SumKnownVolumeUsage(IEnumerable<Volume>? volumes)
    {
        if (volumes is null)
        {
            return null;
        }

        long total = 0;
        try
        {
            foreach (var volume in volumes)
            {
                if (volume.UsageData?.Size is not >= 0)
                {
                    return null;
                }

                total = checked(total + volume.UsageData.Size);
            }
        }
        catch (OverflowException)
        {
            return null;
        }

        return total;
    }
}
