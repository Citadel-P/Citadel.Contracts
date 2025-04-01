using Microsoft.AspNetCore.Http;
using LightResults;
using Hosting.Common.ErrorTypes;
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
        { typeof(ForbiddenError), StatusCodes.Status403Forbidden }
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
        where TModel : class
    {
        return result.IsSuccess(out var value)
            ? TypedResults.Ok(mapper(value))
            : HandleFailure(result);
    }

    private static ProblemHttpResult HandleFailure(LightResults.IResult result)
    {
        _ = result.IsFailure(out var error);

        if (error is ClientRpcException rpcException)
        {
            return HandleClientRpcException(result, error, rpcException);
        }

        if (ErrorStatusCodes.TryGetValue(error?.GetType(), out var statusCode))
        {
            return TypedResults.Problem(error?.Message, statusCode: statusCode);
        }

        return TypedResults.Problem($"Unhandled error type {error?.GetType()}", statusCode: StatusCodes.Status500InternalServerError);
    }

    private static ProblemHttpResult HandleClientRpcException(LightResults.IResult result, IError? error, ClientRpcException rpcException)
    {
        return rpcException.StatusCode switch
        {
            Grpc.Core.StatusCode.NotFound => TypedResults.Problem(error?.Message, statusCode: StatusCodes.Status404NotFound),
            Grpc.Core.StatusCode.InvalidArgument => TypedResults.Problem(ToValidationProblem(result).ProblemDetails),
            Grpc.Core.StatusCode.FailedPrecondition => TypedResults.Problem(error?.Message, statusCode: StatusCodes.Status412PreconditionFailed),
            Grpc.Core.StatusCode.PermissionDenied => TypedResults.Problem(error?.Message, statusCode: StatusCodes.Status403Forbidden),
            Grpc.Core.StatusCode.Unauthenticated => TypedResults.Problem(error?.Message, statusCode: StatusCodes.Status401Unauthorized),
            Grpc.Core.StatusCode.Unavailable => TypedResults.Problem(error?.Message, statusCode: StatusCodes.Status503ServiceUnavailable),
            _ => TypedResults.Problem(error?.Message, statusCode: StatusCodes.Status500InternalServerError)
        };
    }

    private static ValidationProblem ToValidationProblem(LightResults.IResult result)
    {
        var errors = new Dictionary<string, string[]>();
        foreach (var error in result?.Errors ?? Array.Empty<IError>())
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

        return TypedResults.ValidationProblem(errors);
    }
}