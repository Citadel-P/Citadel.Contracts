using LightResults;
using System.Security.Claims;
using Hosting.Common.Attributes;

namespace Hosting.Common.Pipelines.Interfaces;

public interface IPermissionService
{
    Task<Result> EnforceAsync<TMessage>(TMessage message, ClaimsPrincipal user, CancellationToken cancellationToken = default) where TMessage : notnull;

    // Legacy authorization methods are preserved for compatibility but should route to ResolvePermissionsAsync.
    Task<PermissionMetadata> ResolvePermissionsAsync(
        Guid userId,
        ResourceType resourceType,
        Guid? resourceId,
        CancellationToken ct = default);
    // Note: legacy HasPermission* methods removed from the contract. Use ResolvePermissionsAsync
    // and PermissionMetadata.Has(...) instead for runtime checks.
}
