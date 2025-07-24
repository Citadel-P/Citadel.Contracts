using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Hosting.OpenApi;
// OAS 3.0.1 does not support multiple Set-Cookie see https://github.com/OAI/OpenAPI-Specification/issues/1237
public class ProduceCookieOperationTransformer : IOpenApiOperationTransformer
{
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        if (context.Description.ActionDescriptor.EndpointMetadata.FirstOrDefault(s => s.GetType() == typeof(ProduceCookieAttribute)) is not ProduceCookieAttribute cookieAttribute)
            return Task.CompletedTask;

        var cookieHeaders = new Dictionary<string, IOpenApiHeader>();

        foreach (var description in cookieAttribute.Descriptions)
        {
            cookieHeaders.Add(description, new OpenApiHeader // ["Set-Cookie"]
            {
                Description = description,
                Schema = new OpenApiSchema
                {
                    Type = JsonSchemaType.String
                }
            });
        }
        
        var response = operation.Responses?.FirstOrDefault(s => s.Key == "200");
        if (response?.Value == null)
        {
            operation.Responses?.Add("200", new OpenApiResponse { Headers = cookieHeaders });
        }
        else
        {
            foreach (var header in cookieHeaders)
            {
                response.Value.Value.Headers?.TryAdd(header.Key, header.Value);
            }
        }
        
        return Task.CompletedTask;
    }
}

public static class ProduceCookieOperationTransformerExtension
{
    public static TBuilder ProduceCookie<TBuilder>(this TBuilder builder, params string[] descriptions) where TBuilder : IEndpointConventionBuilder
        => builder.WithMetadata(new ProduceCookieAttribute(descriptions));
}

public sealed class ProduceCookieAttribute(params string[] Descriptions) : Attribute
{
    public string[] Descriptions { get; } = Descriptions;
}
