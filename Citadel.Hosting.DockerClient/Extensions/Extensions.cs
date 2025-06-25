using System.Net;
using Hosting.Common.ErrorTypes;
using LightResults;
using Refit;

namespace Hosting.DockerClient.Extensions;

public static class Extensions
{

    public static Result<T> ToError<T>(this ApiException ex) where T : class
    {
        return ex.StatusCode switch
        {
            HttpStatusCode.BadRequest => Result.Failure<T>(new BadRequestError(ex.Message)),
            HttpStatusCode.Forbidden => Result.Failure<T>(new ForbiddenError(ex.Message)),
            HttpStatusCode.Conflict => Result.Failure<T>(new ConflictError(ex.Message)),
            HttpStatusCode.NotFound => Result.Failure<T>(new NotFoundError(ex.Message)),
            HttpStatusCode.Unauthorized => Result.Failure<T>(new UnauthorizedError(ex.Message)),
            _ => Result.Failure<T>(new InternalServerError(ex.Message))
        };
    }

    public static Result ToError(this ApiException ex)
    {
        return ex.StatusCode switch
        {
            HttpStatusCode.BadRequest => Result.Failure(new BadRequestError(ex.Message)),
            HttpStatusCode.Forbidden => Result.Failure(new ForbiddenError(ex.Message)),
            HttpStatusCode.Conflict => Result.Failure(new ConflictError(ex.Message)),
            HttpStatusCode.NotFound => Result.Failure(new NotFoundError(ex.Message)),
            HttpStatusCode.Unauthorized => Result.Failure(new UnauthorizedError(ex.Message)),
            _ => Result.Failure(new InternalServerError(ex.Message))
        };
    }
}