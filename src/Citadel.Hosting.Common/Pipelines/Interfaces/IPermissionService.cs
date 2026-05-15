using LightResults;
using System.Security.Claims;

namespace Hosting.Common.Pipelines.Interfaces;

public interface IPermissionService
{
    Task<Result> EnforceAsync<TMessage>(TMessage message, ClaimsPrincipal user, CancellationToken cancellationToken = default) where TMessage : notnull;

    Task<bool> HasPermissionAsync(
        Guid userId,
        ResourceType resourceType,
        PermissionLevel permissionLevel,
        SpecificPermission specificPermission,
        Guid? resourceId,
        CancellationToken ct);

    Task<bool> HasPermissionForAllAsync(
        Guid userId,
        ResourceType resourceType,
        PermissionLevel permissionLevel,
        SpecificPermission specificPermission,
        Guid[] resourceIds,
        CancellationToken ct);
}
