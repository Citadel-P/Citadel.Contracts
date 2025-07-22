using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.ObjectPool;

namespace Hosting.Common.Utils;

public class ListPoolPolicy<T> : PooledObjectPolicy<List<T>>
{
    public override List<T> Create() => [];

    public override bool Return(List<T> obj)
    {
        obj.Clear();
        return true;
    }
}