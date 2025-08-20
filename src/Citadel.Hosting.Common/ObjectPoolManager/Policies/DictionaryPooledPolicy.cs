using Microsoft.Extensions.ObjectPool;

namespace Hosting.Common.ObjectPoolManager.Policies;

public class DictionaryPooledPolicy<K, V> : PooledObjectPolicy<Dictionary<K, V>> where K : notnull
{
    public override Dictionary<K, V> Create() => [];

    public override bool Return(Dictionary<K, V> obj)
    {
        obj.Clear();
        return true;
    }
}
