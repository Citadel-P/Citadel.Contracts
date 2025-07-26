using Microsoft.Extensions.ObjectPool;

namespace Hosting.Common.ObjectPoolManager.Policies;

public class ListPoolPolicy<T> : PooledObjectPolicy<List<T>>
{
    public override List<T> Create() => [];

    public override bool Return(List<T> obj)
    {
        obj.Clear();
        return true;
    }
}