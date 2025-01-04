using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc;
using LightResults;
using Hosting.Common.ErrorTypes;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Hosting.Extensions;

public static class ControllerExtensions
{
    public static ActionResult HandleResultForNoContent(this ControllerBase controller, Result result)
    {
        return result.IsSuccess()
                    ? controller.NoContent()
                    : HandleFailure(controller, result);
    }

    public static ActionResult<TView> HandleResult<TView>(this ControllerBase controller, Result<TView> result) where TView : class
    {
        return result.IsSuccess(out var value)
                    ? value
                    : HandleFailure(controller, result);
    }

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

    public static ActionResult<TView> HandleResult<TModel, TView>(this ControllerBase controller, Result<TModel> result, Func<TModel, TView> mapper)
        where TModel : class
    {
        return result.IsSuccess(out var value)
                    ? mapper(value)
                    : HandleFailure(controller, result);
    }
    private static ProblemHttpResult HandleFailure(LightResults.IResult result)
    {
        var isError = result.IsFailure(out var error);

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
        else throw new NotImplementedException($"Unhandled error type {error?.GetType()}");
    }

    private static ValidationProblem ToValidationProblem(LightResults.IResult result)
    {
        var errors = new Dictionary<string, string[]>();
        foreach (var error in result?.Errors ?? [])
        {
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

    private static ActionResult HandleFailure(ControllerBase controller, LightResults.IResult result)
    {
        var isError = result.IsFailure(out var error);
        
        if (controller.HttpContext.RequestAborted.IsCancellationRequested)
        {
            return controller.Problem(error?.Message, statusCode: StatusCodes.Status499ClientClosedRequest);
        }
        if (error is NotFoundError)
        {
            return controller.Problem(error?.Message, statusCode: StatusCodes.Status404NotFound);
        }
        else if (error is ConflictError)
        {
            return controller.Problem(error?.Message, statusCode: StatusCodes.Status409Conflict);
        }
        else if (error is BadGatewayError)
        {
            return controller.Problem(error?.Message, statusCode: StatusCodes.Status502BadGateway);
        }
        else if (error is BadRequestError)
        {
            return controller.ToValidationProblem(result);
        }
        else throw new NotImplementedException($"Unhandled error type {error.GetType()}");
    }

    private static ActionResult ToValidationProblem(this ControllerBase controller, LightResults.IResult result)
    {
        var modelState = new ModelStateDictionary();
        foreach (var error in result?.Errors?.FirstOrDefault()?.Metadata)
        {
            modelState.AddModelError(error.Key, error.Value.ToString());
        }
        return controller.ValidationProblem(modelState);
    }
}