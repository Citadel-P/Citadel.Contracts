using Hosting.Common.Exceptions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Hosting.Middlewares;

/// <summary>
/// Middleware that intercepts unhandled exceptions during HTTP request processing,
/// logs them with appropriate severity, and generates standardized error responses
/// using Problem Details.
/// </summary>
internal sealed class UnhandledExceptionMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, ILogger<UnhandledExceptionMiddleware> logger)
    {
        try
        {
            await next(context);
        }
        catch (InvalidEnumValueException ex)
        {
            logger.LogWarning(ex, "Request finished in error with Status 400.");
            await WriteResponse(context, ex, StatusCodes.Status400BadRequest, "Invalid JSON input");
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
                await WriteResponse(context, ex, StatusCodes.Status499ClientClosedRequest);
            }
            else
            {
                logger.LogCritical(ex, "Request finished in fatal error with Status 500.");
                await WriteResponse(context, ex, StatusCodes.Status500InternalServerError);
            }
        }
    }

    private static async Task WriteResponse(HttpContext context, Exception ex, int statusCode, string? title = null)
    {
        if (statusCode == 499) return;

        context.Response.Clear();
        context.Response.StatusCode = statusCode;

        var problemDetailsService = context.RequestServices.GetRequiredService<IProblemDetailsService>();
        var problemDetails = new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails =
                {
                    Status = statusCode,
                    Title = title,
                    Detail = ex.Message,
                },
            Exception = ex
        };
        await problemDetailsService.WriteAsync(problemDetails);
    }
}