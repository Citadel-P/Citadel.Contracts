using Microsoft.Extensions.Caching.Memory;
using System.Collections.Concurrent;

namespace Hosting.DockerClient.Services;

public interface ICacheService
{
    ValueTask<T?> GetOrCreate<T>(string key,Func<CancellationToken, Task<T?>> factory,TimeSpan ttl,
        CancellationToken cancellationToken = default);
    void Remove(string key);
}

internal class CacheService(IMemoryCache memoryCache) : ICacheService, IDisposable
{
    private readonly SemaphoreSlim daemonLock = new(1, 1);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> locks = new();

    public async ValueTask<T?> GetOrCreate<T>(string key, Func<CancellationToken, Task<T?>> factory, TimeSpan ttl,
       CancellationToken cancellationToken = default)
    {
        if (memoryCache.TryGetValue<T>(key, out var cached))
            return cached;

        var sem = locks.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));

        await sem.WaitAsync(cancellationToken);
        try
        {
            if (memoryCache.TryGetValue<T>(key, out var doubleChecked))
                return doubleChecked;

            var value = await factory(cancellationToken).ConfigureAwait(false);

            if (value != null)
            {
                memoryCache.Set(
                    key,
                    value,
                    new MemoryCacheEntryOptions
                    {
                        AbsoluteExpirationRelativeToNow = ttl,
                        Priority = CacheItemPriority.Low
                    });
            }

            return value;
        }
        finally
        {
            sem.Release();
        }
    }

    public void Remove(string key)
    {
        memoryCache.Remove(key);

        if (locks.TryRemove(key, out var sem))
            sem.Dispose();
    }

    public void Dispose()
    {
        daemonLock.Dispose();

        foreach (var kvp in locks)
            kvp.Value.Dispose();

        locks.Clear();
    }
}