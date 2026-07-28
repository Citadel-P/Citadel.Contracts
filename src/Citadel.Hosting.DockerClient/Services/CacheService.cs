using Microsoft.Extensions.Caching.Memory;

namespace Hosting.DockerClient.Services;

public interface ICacheService
{
    ValueTask<T?> GetOrCreate<T>(string key,Func<CancellationToken, Task<T?>> factory,TimeSpan ttl,
        CancellationToken cancellationToken = default);
    void Remove(string key);
}

internal class CacheService(IMemoryCache memoryCache) : ICacheService, IDisposable
{
    private const int LockStripeCount = 64;
    private readonly SemaphoreSlim[] locks = Enumerable
        .Range(0, LockStripeCount)
        .Select(static _ => new SemaphoreSlim(1, 1))
        .ToArray();

    public async ValueTask<T?> GetOrCreate<T>(string key, Func<CancellationToken, Task<T?>> factory, TimeSpan ttl,
       CancellationToken cancellationToken = default)
    {
        if (memoryCache.TryGetValue<T>(key, out var cached))
            return cached;

        var sem = locks[(uint)StringComparer.Ordinal.GetHashCode(key) % LockStripeCount];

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
    }

    public void Dispose()
    {
        foreach (var sem in locks)
            sem.Dispose();
    }
}
