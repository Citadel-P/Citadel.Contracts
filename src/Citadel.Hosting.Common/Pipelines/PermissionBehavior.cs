using Hosting.Common.Abstraction;
using Hosting.Common.ErrorTypes;
using Hosting.Common.Pipelines.Interfaces;
using Mediator;

namespace Hosting.Common.Pipelines;

public sealed class PermissionBehavior<TMessage, TResponse>(
    IPermissionService permissionService,
    IUserContextAccessor userContextAccessor,
    IErrorFactoryProvider errorFactoryProvider) : IPipelineBehavior<TMessage, TResponse> 
    where TMessage : notnull, IMessage
{
    public async ValueTask<TResponse> Handle(TMessage message, MessageHandlerDelegate<TMessage, TResponse> next, CancellationToken cancellationToken)
    {
        var user = userContextAccessor.Current;
        if (user is null)
        {
            return (TResponse)errorFactoryProvider.CreateErrorResult(typeof(TMessage), new UnauthorizedError("Missing user context"));
        }

        if ((message is IAdministratorRequest || message is IHumanPrincipalRequest) && user.IsAuthenticated != true)
        {
            return (TResponse)errorFactoryProvider.CreateErrorResult(
                typeof(TMessage),
                new UnauthorizedError("Authentication is required."));
        }

        if (message is IAdministratorRequest && (!user.IsAdmin || user.PrincipalType == AuthenticatedPrincipalType.ServiceAccount))
        {
            return (TResponse)errorFactoryProvider.CreateErrorResult(
                typeof(TMessage),
                new ForbiddenError("This operation requires an administrator."));
        }

        if (message is IHumanPrincipalRequest && user.PrincipalType != AuthenticatedPrincipalType.User)
        {
            return (TResponse)errorFactoryProvider.CreateErrorResult(
                typeof(TMessage),
                new ForbiddenError("This operation requires an interactive User."));
        }

        if (user.IsAuthenticated != true)
        {
            return await next(message, cancellationToken);
        }

        if (user.IsAdmin)
        {
            return await next(message, cancellationToken);
        }

        var result = await permissionService.EnforceAsync(message, user.ActorId, cancellationToken);
        if (result.IsFailure(out var error))
        {
            return (TResponse)errorFactoryProvider.CreateErrorResult(typeof(TMessage), error);
        }

        return await next(message, cancellationToken);
    }

}
