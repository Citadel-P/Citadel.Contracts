using Hosting.Common.Attributes;
using Hosting.Common.Pipelines.Interfaces;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;

namespace Hosting.OpenApi;

public class RequirePermissionOperationTransformer(IPermissionMetadataProvider permissionMetadataProvider) : IOpenApiOperationTransformer
{
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        foreach (var param in context.Description.ParameterDescriptions)
        {
            
            var permissions = context.Description.ActionDescriptor.EndpointMetadata.Where(s => s.GetType() == typeof(RequirePermissionAttribute))?.Cast<RequirePermissionAttribute>();
            if (permissions == null || !permissions.Any())
                continue;

            // Append to operation description
            operation.Description ??= string.Empty;
            operation.Description += "\n\n🔐 **Required Permissions:**\n";
            foreach (var perm in permissions)
                operation.Description += $"- {perm.Permission}\n";

            // Add custom OpenAPI extension
            var openApiArray = new OpenApiArray();
            foreach (var perm in permissions)
                openApiArray.Add(new OpenApiString(perm.Permission));

            operation.Extensions["x-required-permissions"] = openApiArray;
        }

        return Task.CompletedTask;
    }
}