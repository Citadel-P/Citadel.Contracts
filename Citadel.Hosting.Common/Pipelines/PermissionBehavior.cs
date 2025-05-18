using Hosting.Common.Attributes;
using Hosting.Common.ErrorTypes;
using Hosting.Common.Extensions;
using Mediator;
using Microsoft.AspNetCore.Http;

namespace Hosting.Common.Pipelines;

public sealed class PermissionBehavior<TMessage, TResponse>(IHttpContextAccessor contextAccessor) : IPipelineBehavior<TMessage, TResponse> 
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
        var permissionAttributes = Attribute.GetCustomAttributes(message.GetType(), typeof(RequirePermissionAttribute), true);
        if (permissionAttributes.Length == 0)
        {
            return await next(message, cancellationToken);
        }

        foreach (RequirePermissionAttribute attr in permissionAttributes)
        {
            if (!user.HasPermission(attr.Permission))
            {
                return GenericDispatcher<TResponse>.HandleError(new UnauthorizedError($"Missing permission: {attr.Permission}"));
            }
        }
        
        return await next(message, cancellationToken);
    }

}
