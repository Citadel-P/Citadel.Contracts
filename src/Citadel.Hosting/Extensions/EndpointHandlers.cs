using Grpc.Core;
using Hosting.Common.ErrorTypes;
using LightResults;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Hosting.Extensions;

public static class EndpointHandlers
{
    private static readonly Dictionary<Type, int> ErrorStatusCodes = new()
    {
        { typeof(NotFoundError), StatusCodes.Status404NotFound },
        { typeof(ConflictError), StatusCodes.Status409Conflict },
        { typeof(BadGatewayError), StatusCodes.Status502BadGateway },
        { typeof(BadRequestError), StatusCodes.Status400BadRequest },
        { typeof(UnauthorizedError), StatusCodes.Status401Unauthorized },
        { typeof(ForbiddenError), StatusCodes.Status403Forbidden },
        { typeof(ServiceUnavailableError), StatusCodes.Status503ServiceUnavailable },
    };

    public static Results<NoContent, ProblemHttpResult> HandleResultForNoContent(Result result)
    {
        return result.IsSuccess()
            ? TypedResults.NoContent()
            : HandleFailure(result);
    }

    public static Results<Ok<TView>, ProblemHttpResult> HandleResult<TView>(Result<TView> result) where TView : class
    {
        return result.IsSuccess(out var value)
            ? TypedResults.Ok(value)
            : HandleFailure(result);
    }

    public static Results<Ok<TView>, ProblemHttpResult> HandleResult<TModel, TView>(Result<TModel> result, Func<TModel, TView> mapper)
    {
        return result.IsSuccess(out var value)
            ? TypedResults.Ok(mapper(value))
            : HandleFailure(result);
    }

    public static async Task<Results<Ok<TView>, ProblemHttpResult>> HandleResult<TModel, TPermission, TView>(Result<TModel> result, TPermission permission, Func<TModel, TPermission, Task<TView>> mapper)
        where TPermission: class
    {
        return result.IsSuccess(out var value)
            ? TypedResults.Ok(await mapper(value, permission))
            : HandleFailure(result);
    }

    private static ProblemHttpResult HandleFailure(LightResults.IResult result)
    {
        _ = result.IsFailure(out var error);

        if (error is ClientRpcException rpcException)
        {
            return HandleClientRpcException(result, error, rpcException);
        }

        else if (error?.GetType() is not null && ErrorStatusCodes.TryGetValue(error.GetType(), out var statusCode))
        {
            return statusCode == 400
                ? TypedResults.Problem(ToValidationProblem(result))
                : TypedResults.Problem(
                    error?.Message,
                    type: GetProblemType(error),
                    statusCode: statusCode,
                    extensions: ToProblemExtensions(error));
        }
        
        return TypedResults.Problem(error?.Message ?? $"Unhandled error type {error?.GetType()}", statusCode: StatusCodes.Status500InternalServerError);
    }

    private static ProblemHttpResult HandleClientRpcException(LightResults.IResult result, IError error, ClientRpcException rpcException)
    {
        return rpcException.StatusCode switch
        {
            StatusCode.NotFound => TypedResults.Problem(error?.Message, statusCode: StatusCodes.Status404NotFound),
            StatusCode.InvalidArgument => TypedResults.Problem(ToValidationProblem(result)),
            StatusCode.FailedPrecondition => TypedResults.Problem(error?.Message, statusCode: StatusCodes.Status412PreconditionFailed),
            StatusCode.PermissionDenied => TypedResults.Problem(error?.Message, statusCode: StatusCodes.Status403Forbidden),
            StatusCode.Unauthenticated => TypedResults.Problem(error?.Message, statusCode: StatusCodes.Status401Unauthorized),
            StatusCode.Unavailable => TypedResults.Problem(error?.Message, statusCode: StatusCodes.Status503ServiceUnavailable),
            _ => TypedResults.Problem(error?.Message, statusCode: StatusCodes.Status500InternalServerError)
        };
    }

    private static HttpValidationProblemDetails ToValidationProblem(LightResults.IResult result)
    {
        var errors = new Dictionary<string, string[]>();
        foreach (var error in result?.Errors ?? [])
        {
            if (error.Metadata.Count == 0)
            {
                errors["0"] = [error.Message];
                break;
            }
            foreach (var err in error.Metadata)
            {
                if (err.Value is string[] errs)
                {
                    errors[err.Key] = errs;
                }
            }
        }

        return new HttpValidationProblemDetails(errors);
    }

    public static Results<Created<TView>, ProblemHttpResult> HandleCreated<TModel, TView>(
        Result<TModel> result,
        Func<TModel, TView> mapper,
        Func<TModel, string> location)
    {
        return result.IsSuccess(out var value)
            ? TypedResults.Created(location(value), mapper(value))
            : HandleFailure(result);
    }

    private static Dictionary<string, object?>? ToProblemExtensions(IError? error)
    {
        if (error is null || error.Metadata.Count == 0)
            return null;

        return error.Metadata
            .Where(static kvp => kvp.Key != "problemType")
            .ToDictionary(kvp => kvp.Key, kvp => (object?)kvp.Value);
    }

    private static string? GetProblemType(IError? error)
        => error?.Metadata.TryGetValue("problemType", out var value) == true
            ? value as string
            : null;
}
