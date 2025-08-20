using LightResults;

namespace Hosting.Extensions;

public static class ServiceResultHandlers
{

    public static Result HandleResultForNoContent<T>(Result<T> result)
    {
        return result.IsFailure(out var error)
            ? Result.Failure(error)
            : Result.Success();
    }
    public static Result<TView> HandleResult<TModel, TView>(Result<TModel> result, Func<TModel, TView> mapper)
        where TModel : class
    {
        return result.IsSuccess(out var value, out var error)
            ? mapper(value)
            : Result.Failure<TView>(error);
    }
}