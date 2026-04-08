using Hosting.Common.ErrorTypes;
using Hosting.Common.Extensions;
using Hosting.Common.Pipelines.Interfaces;
using Mediator;
using Microsoft.AspNetCore.Http;
using System.Runtime.CompilerServices;
using System.Security.Claims;

namespace Hosting.Common.Pipelines;

public sealed class StreamPermissionBehavior<TMessage, TResponse>(
    IHttpContextAccessor contextAccessor,
    IPermissionService permissionService)
    : IStreamPipelineBehavior<TMessage, TResponse>
    where TMessage : notnull, IStreamMessage
{
    public IAsyncEnumerable<TResponse> Handle(
        TMessage message,
        StreamHandlerDelegate<TMessage, TResponse> next,
        CancellationToken cancellationToken)
    {
        var user = contextAccessor.HttpContext?.User;

        if (user is null)
            return Fail(StatusCodes.Status401Unauthorized);

        if (user.Identity?.IsAuthenticated != true)
            return next(message, cancellationToken);

        if (user.IsAdmin())
            return next(message, cancellationToken);

        return Execute(message, user, next, cancellationToken);
    }

    private async IAsyncEnumerable<TResponse> Execute(
        TMessage message,
        ClaimsPrincipal user,
        StreamHandlerDelegate<TMessage, TResponse> next,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var result = await permissionService.EnforceAsync(message, user, ct);

        if (result.IsFailure(out var error))
        {
            contextAccessor.HttpContext!.Response.StatusCode =
                error is UnauthorizedError 
                ? StatusCodes.Status401Unauthorized 
                : StatusCodes.Status403Forbidden;

            yield break;
        }

        await foreach (var item in next(message, ct))
            yield return item;
    }

    private static async IAsyncEnumerable<TResponse> Fail(int statusCode)
    {
        yield break;
    }
}