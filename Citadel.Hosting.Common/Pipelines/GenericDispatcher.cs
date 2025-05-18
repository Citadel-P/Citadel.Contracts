using System.Collections.Concurrent;
using System.Reflection;
using LightResults;

namespace Hosting.Common.Pipelines;

internal static class GenericDispatcher<TResponse>
{
    private static readonly ConcurrentDictionary<Type, Func<IError, TResponse>> Cache = [];

    internal static TResponse HandleError(IError error)
    {
        if (typeof(TResponse) == typeof(Result))
            return (TResponse)(object)Result.Failure(error);

        if (typeof(TResponse).IsGenericType &&
            typeof(TResponse).GetGenericTypeDefinition() == typeof(Result<>))
        {
            Type innerType = typeof(TResponse).GetGenericArguments()[0];

            return GenericDispatcher<TResponse>.Dispatch(innerType, error);
        }

        throw new InvalidOperationException($"Unsupported response type for validation: {typeof(TResponse)}");
    }

    private static TResponse Dispatch(Type type, IError error)
    {
        var factory = Cache.GetOrAdd(type, CreateFactory);
        return factory(error);
    }

    private static Func<IError, TResponse> CreateFactory(Type type)
    {
        var method = typeof(GenericDispatcher<TResponse>).GetMethod(nameof(CreateTyped), BindingFlags.NonPublic | BindingFlags.Static)!;
        var generic = method.MakeGenericMethod(type);
        return (Func<IError, TResponse>)generic.Invoke(null, null)!;
    }

    private static Func<IError, TResponse> CreateTyped<T>()
    {
        return error => (TResponse)(object)Result.Failure<T>(error)!;
    }
}
