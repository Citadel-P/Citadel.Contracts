using Hosting.Common.ErrorTypes;
using Hosting.Common.Extensions;
using Hosting.Common.Pipelines.Interfaces;
using Mediator;
using Microsoft.AspNetCore.Http;

namespace Hosting.Common.Pipelines;

public sealed class PermissionBehavior<TMessage, TResponse>(
    IHttpContextAccessor contextAccessor,
    IPermissionService permissionService,
    IErrorFactoryProvider errorFactoryProvider) : IPipelineBehavior<TMessage, TResponse> 
    where TMessage : notnull, IMessage
{
    public async ValueTask<TResponse> Handle(TMessage message, MessageHandlerDelegate<TMessage, TResponse> next, CancellationToken cancellationToken)
    {
        var user = (contextAccessor.HttpContext?.User);
        if (user is null)
        {
            return (TResponse)errorFactoryProvider.CreateErrorResult(typeof(TMessage), new UnauthorizedError("Missing user context"));
        }

        if (user.Identity?.IsAuthenticated != true)
        {
            return await next(message, cancellationToken);
        }

        if (user.IsAdmin())
        {
            return await next(message, cancellationToken);
        }

        var result = await permissionService.EnforceAsync(message, user, cancellationToken);
        if (result.IsFailure(out var error))
        {
            return (TResponse)errorFactoryProvider.CreateErrorResult(typeof(TMessage), error);
        }

        return await next(message, cancellationToken);
    }

}
