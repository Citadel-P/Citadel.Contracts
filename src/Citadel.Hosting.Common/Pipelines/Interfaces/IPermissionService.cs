using Hosting.Common.Attributes;
using LightResults;
using Mediator;
using System.Security.Claims;

namespace Hosting.Common.Pipelines.Interfaces;

public interface IPermissionService
{
    Task<Result> EnforceAsync(IMessage message, ClaimsPrincipal user, CancellationToken cancellationToken = default);

    Task<bool> HasPermissionAsync(Guid userId, ResourceType resourceType, ResourceAction action, Guid? resourceId, CancellationToken ct);
}
