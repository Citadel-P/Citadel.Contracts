using Microsoft.Extensions.Caching.Memory;

namespace Hosting.DockerClient.Services;

public interface ICacheService
{
    string DaemonIdKey { get; }

    ValueTask<string> GetDaemonId(CancellationToken cancelationToken = default);
    ValueTask<T?> GetOrCreateContainerStats<T>(string key,Func<CancellationToken, Task<T>> factory,
        TimeSpan ttl,CancellationToken cancellationToken = default);
}

internal class CacheService(IMemoryCache memoryCache, IDockerClient dockerClient) : ICacheService
{
    public string DaemonIdKey => "DaemonId";

    public async ValueTask<string> GetDaemonId(CancellationToken cancellationToken = default)
    {
        if (!memoryCache.TryGetValue(DaemonIdKey, out string? daemonId))
        {
            var sysInfo = await dockerClient.SystemInfo(cancellationToken);
            memoryCache.Set(DaemonIdKey, sysInfo.ID);
            return sysInfo.ID;
        }

        return daemonId ?? throw new ArgumentNullException(nameof(daemonId));
    }

    public async ValueTask<T?> GetOrCreateContainerStats<T>(string key,Func<CancellationToken, Task<T>> factory,
        TimeSpan ttl, CancellationToken cancellationToken = default)
    {
        if (memoryCache.TryGetValue<T>(key, out var cached))
        {
            return cached;
        }

        var value = await factory(cancellationToken).ConfigureAwait(false);

        memoryCache.Set(key, value, ttl);

        return value;
    }
}
