using Microsoft.Extensions.ObjectPool;

namespace Hosting.Common.ObjectPoolManager.Policies;

public class ObjectPoolPolicy<T> : PooledObjectPolicy<T> where T : class, new()
{
    public override T Create() => new();

    public override bool Return(T obj) => true;
}