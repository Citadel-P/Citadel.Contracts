using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Hosting.Common;

namespace Hosting.Middlewares;

/// <summary>
/// Middleware responsible of handling application exceptions
/// </summary>
internal sealed class UnhandledExceptionMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, ILogger<UnhandledExceptionMiddleware> logger)
    {
        try
        {
            await next(context);
        }
        catch (Exception ex)
        {
            if (context.Response.HasStarted)
            {
                logger.LogError(ex, "Response header has been sent to the client.");
            }

            // To prevent 'A task was canceled' error
            if (context.RequestAborted.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Request finished in error with Status 499.");

                await WrightResponse(context, StatusCodes.Status499ClientClosedRequest, ex);
            }
            else
            {
                logger.LogCritical(ex, "Request finished in fatal error with Status 500.");

                await WrightResponse(context, StatusCodes.Status500InternalServerError, ex);
            }
        }
    }

    private static async Task WrightResponse(HttpContext context, int statusCode, Exception ex)
    {
        if (statusCode == 499) return;

        var problemFactory = context.RequestServices.GetRequiredService<ProblemDetailsFactory>();

        context.Response.Clear();
        context.Response.StatusCode = statusCode;

        var problem = problemFactory.CreateProblemDetails(context, context.Response.StatusCode, detail: ex.Message);

        if (context.RequestServices.GetRequiredService<IHostEnvironment>().IsDevelopment())
        {
            problem.Extensions["exception"] = ex.ToString();
        }

        await context.Response.WriteAsJsonAsync(problem,
                                                type: typeof(ProblemDetails),
                                                context: ProblemDetailsSerializerContext.Default,
                                                contentType: Constants.Api.ProblemContentType,
                                                cancellationToken: context.RequestAborted);
    }
}


[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Default)]
[JsonSerializable(typeof(ProblemDetails))]
public partial class ProblemDetailsSerializerContext : JsonSerializerContext
{
}