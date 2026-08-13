using Hosting.Common.Abstraction;
using Hosting.Common.ErrorTypes;
using Hosting.Common.Pipelines.Interfaces;
using Mediator;
using Microsoft.AspNetCore.Http;
using System.Runtime.CompilerServices;

namespace Hosting.Common.Pipelines;

public sealed class StreamPermissionBehavior<TMessage, TResponse>(
    IUserContextAccessor userContextAccessor,
    IPermissionService permissionService,
    IHttpContextAccessor httpContextAccessor)
    : IStreamPipelineBehavior<TMessage, TResponse>
    where TMessage : notnull, IStreamMessage
{
    public IAsyncEnumerable<TResponse> Handle(
        TMessage message,
        StreamHandlerDelegate<TMessage, TResponse> next,
        CancellationToken cancellationToken)
    {
        var user = userContextAccessor.Current;

        if (user is null)
            return Fail(StatusCodes.Status401Unauthorized);

        if (user.IsAuthenticated != true)
            return Fail(StatusCodes.Status401Unauthorized);

        if (message is IAdministratorRequest
            && (!user.IsAdmin || user.PrincipalType == AuthenticatedPrincipalType.ServiceAccount))
            return Fail(StatusCodes.Status403Forbidden);

        if (message is IHumanPrincipalRequest && user.PrincipalType != AuthenticatedPrincipalType.User)
            return Fail(StatusCodes.Status403Forbidden);

        if (user.IsAdmin)
            return next(message, cancellationToken);

        return Execute(message, user.ActorId, next, cancellationToken);
    }

    private async IAsyncEnumerable<TResponse> Execute(
        TMessage message,
        Guid userId,
        StreamHandlerDelegate<TMessage, TResponse> next,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var result = await permissionService.EnforceAsync(message, userId, ct);

        if (result.IsFailure(out var error))
        {
            SetResponseStatus(error is UnauthorizedError
                ? StatusCodes.Status401Unauthorized
                : StatusCodes.Status403Forbidden);
            yield break;
        }

        await foreach (var item in next(message, ct))
            yield return item;
    }

    private async IAsyncEnumerable<TResponse> Fail(int statusCode)
    {
        SetResponseStatus(statusCode);
        await Task.CompletedTask;
        yield break;
    }

    private void SetResponseStatus(int statusCode)
    {
        var response = httpContextAccessor.HttpContext?.Response;
        if (response is not null && !response.HasStarted)
            response.StatusCode = statusCode;
    }
}
