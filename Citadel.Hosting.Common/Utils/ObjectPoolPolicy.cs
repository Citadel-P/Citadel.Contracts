using Microsoft.Extensions.ObjectPool;

namespace Hosting.Common.Utils;

public class ObjectPoolPolicy<T> : PooledObjectPolicy<T> where T : class, new()
{
    public override T Create() => new();

    public override bool Return(T obj) => true;
}