using System.Net;
using System.Text.Json.Serialization;
using Hosting.Common.ErrorTypes;
using LightResults;
using Refit;
using static Hosting.DockerClient.Extensions.Extensions;

namespace Hosting.DockerClient.Extensions;

public static class Extensions
{

    public static Result<T> ToError<T>(this ApiException ex) where T : class
    {
        var message = GetDockerApiErrorMessage(ex.Content ?? "") ?? ex.Message;
        return ex.StatusCode switch
        {
            HttpStatusCode.BadRequest => Result.Failure<T>(new BadRequestError(message)),
            HttpStatusCode.Forbidden => Result.Failure<T>(new ForbiddenError(message)),
            HttpStatusCode.Conflict => Result.Failure<T>(new ConflictError(message)),
            HttpStatusCode.NotFound => Result.Failure<T>(new NotFoundError(message)),
            HttpStatusCode.Unauthorized => Result.Failure<T>(new UnauthorizedError(message)),
            _ => Result.Failure<T>(new InternalServerError(message))
        };
    }

    public static Result ToError(this ApiException ex)
    {
        var message = GetDockerApiErrorMessage(ex.Content ?? "") ?? ex.Message;
        return ex.StatusCode switch
        {
            HttpStatusCode.BadRequest => Result.Failure(new BadRequestError(message)),
            HttpStatusCode.Forbidden => Result.Failure(new ForbiddenError(message)),
            HttpStatusCode.Conflict => Result.Failure(new ConflictError(message)),
            HttpStatusCode.NotFound => Result.Failure(new NotFoundError(message)),
            HttpStatusCode.Unauthorized => Result.Failure(new UnauthorizedError(message)),
            _ => Result.Failure(new InternalServerError(message))
        };
    }

    private static string? GetDockerApiErrorMessage(string content)
    {
        try
        {
            var errorResponse = System.Text.Json.JsonSerializer.Deserialize(content, DockerApiErrorContext.Default.DockerErrorResponse);
            return errorResponse?.Message;
        }
        catch
        {
            return null;
        }
    }

    internal sealed record DockerErrorResponse([property:JsonPropertyName("message")] string? Message);
}


[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Default)]
[JsonSerializable(typeof(DockerErrorResponse))]
internal partial class DockerApiErrorContext : JsonSerializerContext
{
}