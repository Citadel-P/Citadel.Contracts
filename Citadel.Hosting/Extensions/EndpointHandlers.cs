using Microsoft.AspNetCore.Http;
using LightResults;
using Hosting.Common.ErrorTypes;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Hosting.Extensions;

public static class EndpointHandlers
{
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

        if (error is NotFoundError)
        {
            return TypedResults.Problem(error?.Message, statusCode: StatusCodes.Status404NotFound);
        }
        else if (error is ConflictError)
        {
            return TypedResults.Problem(error?.Message, statusCode: StatusCodes.Status409Conflict);
        }
        else if (error is BadGatewayError)
        {
            return TypedResults.Problem(error?.Message, statusCode: StatusCodes.Status502BadGateway);
        }
        else if (error is BadRequestError)
        {
            return TypedResults.Problem(ToValidationProblem(result).ProblemDetails);
        }
        else if (error is ClientRpcException rpcException)
        {
            return HandleClientRpcException(result, error, rpcException);
        }

        else return TypedResults.Problem($"Unhandled error type {error?.GetType()}", statusCode: StatusCodes.Status500InternalServerError);
    }

    private static ProblemHttpResult HandleClientRpcException(LightResults.IResult result, IError? error, ClientRpcException rpcException)
    {
        if (rpcException.StatusCode == Grpc.Core.StatusCode.NotFound)
        {
            return TypedResults.Problem(error?.Message, statusCode: StatusCodes.Status404NotFound);
        }
        else if (rpcException.StatusCode == Grpc.Core.StatusCode.InvalidArgument)
        {
            return TypedResults.Problem(ToValidationProblem(result).ProblemDetails);
        }
        else if (rpcException.StatusCode == Grpc.Core.StatusCode.FailedPrecondition)
        {
            return TypedResults.Problem(error?.Message, statusCode: StatusCodes.Status412PreconditionFailed);
        }
        else if (rpcException.StatusCode == Grpc.Core.StatusCode.PermissionDenied)
        {
            return TypedResults.Problem(error?.Message, statusCode: StatusCodes.Status403Forbidden);
        }
        else if (rpcException.StatusCode == Grpc.Core.StatusCode.Unauthenticated)
        {
            return TypedResults.Problem(error?.Message, statusCode: StatusCodes.Status401Unauthorized);
        }
        else if (rpcException.StatusCode == Grpc.Core.StatusCode.Unavailable)
        {
            return TypedResults.Problem(error?.Message, statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        return TypedResults.Problem(error?.Message, statusCode: StatusCodes.Status500InternalServerError);
    }

    private static ValidationProblem ToValidationProblem(LightResults.IResult result)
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

        return TypedResults.ValidationProblem(errors);
    }

}