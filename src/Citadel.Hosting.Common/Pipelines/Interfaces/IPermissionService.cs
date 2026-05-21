using LightResults;
using System.Security.Claims;
using System.Collections.Generic;
using Hosting.Common.Attributes;

namespace Hosting.Common.Pipelines.Interfaces;

public interface IPermissionService
{
    Task<Result> EnforceAsync<TMessage>(TMessage message, ClaimsPrincipal user, CancellationToken cancellationToken = default) where TMessage : notnull;

    Task<PermissionMetadata> ResolvePermissionsAsync(
        Guid userId,
        ResourceType resourceType,
        Guid? resourceId,
        CancellationToken ct = default);

    Task<IReadOnlyDictionary<Guid, PermissionMetadata>> ResolvePermissionsAsyncForIds(
        Guid userId,
        ResourceType resourceType,
        Guid[] resourceIds,
        CancellationToken ct = default);
}
