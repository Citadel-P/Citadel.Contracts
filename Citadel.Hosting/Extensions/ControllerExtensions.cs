using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc;
using LightResults;
using Hosting.Common.ErrorTypes;

namespace Hosting.Extensions;

public static class ControllerExtensions
{
    public static ActionResult HandleResultForNoContent(this ControllerBase controller, Result result)
    {
        return result.IsSuccess
                    ? controller.NoContent()
                    : HandleFailure(controller, result);
    }

    public static ActionResult<TView> HandleResult<TView>(this ControllerBase controller, Result<TView> result) where TView : class
    {
        return result.IsSuccess
                    ? result.Value
                    : HandleFailure(controller, result);
    }

    public static ActionResult<TView> HandleResult<TModel, TView>(this ControllerBase controller, Result<TModel> result, Func<TModel, TView> mapper)
        where TModel : class
    {
        return result.IsSuccess
                    ? mapper(result.Value)
                    : HandleFailure(controller, result);
    }

    private static ActionResult HandleFailure(ControllerBase controller, LightResults.IResult result)
    {
        if (controller.HttpContext.RequestAborted.IsCancellationRequested)
        {
            return controller.Problem(result.Error.Message, statusCode: StatusCodes.Status499ClientClosedRequest);
        }
        if (result.Error is NotFoundError)
        {
            return controller.Problem(result.Error.Message, statusCode: StatusCodes.Status404NotFound);
        }
        else if (result.Error is ConflictError)
        {
            return controller.Problem(result.Error.Message, statusCode: StatusCodes.Status409Conflict);
        }
        else if (result.Error is BadGatewayError)
        {
            return controller.Problem(result.Error.Message, statusCode: StatusCodes.Status502BadGateway);
        }
        else if (result.Error is BadRequestError)
        {
            return controller.ToValidationProblem(result);
        }
        else throw new NotImplementedException($"Unhandled error type {result.Error.GetType()}");
    }

    private static ActionResult ToValidationProblem(this ControllerBase controller, LightResults.IResult result)
    {
        var modelState = new ModelStateDictionary();
        foreach (var error in result.Errors.FirstOrDefault()?.Metadata)
        {
            modelState.AddModelError(error.Key, error.Value.ToString());
        }
        return controller.ValidationProblem(modelState);
    }
}