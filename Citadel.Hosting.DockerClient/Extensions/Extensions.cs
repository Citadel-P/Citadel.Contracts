using System.Net;
using Hosting.Common.ErrorTypes;
using LightResults;
using Refit;

namespace Hosting.DockerClient.Extensions;

public static class Extensions
{

    public static Result<T> ToError<T>(this ApiException ex) where T : class
    {
        var message = $"{ex.Message}: {ex.Content}";
        return ex.StatusCode switch
        {
            HttpStatusCode.BadRequest => Result.Failure<T>(new BadRequestError(message)),
            HttpStatusCode.Forbidden => Result.Failure<T>(new ForbiddenError(message)),
            HttpStatusCode.Conflict => Result.Failure<T>(new ConflictError(message)),
            HttpStatusCode.NotFound => Result.Failure<T>(new NotFoundError(message)),
            HttpStatusCode.Unauthorized => Result.Failure<T>(new UnauthorizedError(message)),
            _ => Result.Failure<T>(new InternalServerError(ex.Message))
        };
    }

    public static Result ToError(this ApiException ex)
    {
        var message = $"{ex.Message}: {ex.Content}";
        return ex.StatusCode switch
        {
            HttpStatusCode.BadRequest => Result.Failure(new BadRequestError(message)),
            HttpStatusCode.Forbidden => Result.Failure(new ForbiddenError(message)),
            HttpStatusCode.Conflict => Result.Failure(new ConflictError(message)),
            HttpStatusCode.NotFound => Result.Failure(new NotFoundError(message)),
            HttpStatusCode.Unauthorized => Result.Failure(new UnauthorizedError(message)),
            _ => Result.Failure(new InternalServerError(ex.Message))
        };
    }
}