using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.ObjectPool;

namespace Hosting.Common.ObjectPoolManager;

/// <summary>
/// Factory for managing object pools.
/// </summary>
public interface IObjectPoolManager
{
    ObjectPool<T> GetPool<T>() where T : class;
    T Get<T>() where T : class;
    PooledHandle<T> GetPooled<T>() where T : class;
    void Return<T>(T obj) where T : class;
}

public class ObjectPoolManager(ObjectPoolProvider provider, IServiceProvider services) : IObjectPoolManager
{
    private readonly ConcurrentDictionary<Type, object> _pools = new();
    private readonly ConcurrentDictionary<Type, object> _pooledObjectPools = new();

    public ObjectPool<T> GetPool<T>() where T : class
    {
        return (ObjectPool<T>)_pools.GetOrAdd(typeof(T), static (type, ctx) =>
        {
            var (provider, services) = ((ObjectPoolProvider, IServiceProvider))ctx;
            var policy = services.GetRequiredService<IPooledObjectPolicy<T>>();
            return provider.Create(policy);
        }, (provider, services));
    }

    public T Get<T>() where T : class
    {
        return GetPool<T>().Get();
    }

    public PooledHandle<T> GetPooled<T>() where T : class
    {
        var pool = (ObjectPool<PooledHandle<T>>)_pooledObjectPools.GetOrAdd(typeof(T), static (type, ctx) =>
        {
            var (provider, manager) = ((ObjectPoolProvider, IObjectPoolManager))ctx;
            return provider.Create(new PooledHandleWrapperPolicy<T>());
        }, (provider, this));

        var wrapper = pool.Get();
        wrapper.Initialize(this, pool);
        return wrapper;
    }

    public void Return<T>(T obj) where T : class
    {
        GetPool<T>().Return(obj);
    }
}

public sealed class PooledHandle<T> : IDisposable where T : class
{
    private bool _disposed;
    private IObjectPoolManager? _poolManager;
    private ObjectPool<PooledHandle<T>>? _selfPool;

    public T Value { get; private set; } = default!;

    internal void Initialize(IObjectPoolManager poolManager, ObjectPool<PooledHandle<T>> selfPool)
    {
        _poolManager = poolManager;
        _selfPool = selfPool;
        Value = _poolManager.Get<T>();
        _disposed = false;
    }

    internal void Reset()
    {
        Value = null!;
        _poolManager = null;
        _selfPool = null;
        _disposed = false;
    }

    public void Dispose()
    {
        if (_disposed) return;

        _disposed = true;

        _poolManager!.Return(Value);
        _selfPool!.Return(this);
    }
}

public sealed class PooledHandleWrapperPolicy<T> : PooledObjectPolicy<PooledHandle<T>>
    where T : class
{
    public override PooledHandle<T> Create() => new();

    public override bool Return(PooledHandle<T> obj)
    {
        obj.Reset();
        return true;
    }
}

/// <summary>
/// Allows creating objects using a factory function, useful for cases where the object should not expose parameterless constructor.
/// </summary>
public sealed class FuncObjectPolicy<T> : PooledObjectPolicy<T> where T : class
{
    private readonly Func<T> _factory;

    public FuncObjectPolicy(Func<T> factory)
    {
        _factory = factory;
    }

    public override T Create() => _factory();
    public override bool Return(T obj) => true;
}