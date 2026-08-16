using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Hosting.OpenApi;

public sealed class RateLimitOperationTransformer : IOpenApiOperationTransformer
{
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        operation.Responses?.TryAdd("429", new OpenApiResponse
        {
            Description = "Too Many Requests",
            Content = new Dictionary<string, IOpenApiMediaType>
            {
                ["application/json"] = new OpenApiMediaType
                {
                    Schema = new OpenApiSchemaReference("#/components/schemas/ProblemDetails")
                }
            }
        });

        return Task.CompletedTask;
    }
}
