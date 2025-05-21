using Hosting.Common.ErrorTypes;
using Hosting.Common.Extensions;
using Hosting.Common.Pipelines.Interfaces;
using Mediator;
using Microsoft.AspNetCore.Http;

namespace Hosting.Common.Pipelines;

public sealed class PermissionBehavior<TMessage, TResponse>(IHttpContextAccessor contextAccessor, IPermissionMetadataProvider permissionMetadataProvider) : IPipelineBehavior<TMessage, TResponse> 
    where TMessage : notnull, IMessage
{
    public async ValueTask<TResponse> Handle(TMessage message, MessageHandlerDelegate<TMessage, TResponse> next, CancellationToken cancellationToken)
    {
        var user = (contextAccessor.HttpContext?.User);
        if (user is null)
        {
            return GenericDispatcher<TResponse>.HandleError(new UnauthorizedError("Missing user context"));
        }
        // Bypass permission checks for admin users
        if (user.IsAdmin())
        {
            return await next(message, cancellationToken);
        }

        // Check permission for other users
        var requiredPermissions = permissionMetadataProvider.GetPermissionsFor(message.GetType()); // Attribute.GetCustomAttributes(message.GetType(), typeof(RequirePermissionAttribute), true);
        if (requiredPermissions.Count == 0)
        {
            return await next(message, cancellationToken);
        }

        foreach (var permission in requiredPermissions)
        {
            if (!user.HasPermission(permission))
            {
                return GenericDispatcher<TResponse>.HandleError(new UnauthorizedError($"Missing permission: {permission}"));
            }
        }
        
        return await next(message, cancellationToken);
    }

}
