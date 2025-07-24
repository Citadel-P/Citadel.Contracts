using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Hosting.OpenApi;

public sealed class AddCookieOperationTransformer : IOpenApiOperationTransformer
{
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var cookies = context.Description.ActionDescriptor.EndpointMetadata.Where(s => s.GetType() == typeof(WithCookieAttribute));
        if (!cookies.Any()) return Task.CompletedTask;

        operation.Parameters ??= [];
        foreach (var cookieAttribute in cookies.Cast<WithCookieAttribute>())
        {
            operation.Parameters.Add(new OpenApiParameter
            {
                Name = cookieAttribute.CookieName,
                In = ParameterLocation.Cookie,
                Description = cookieAttribute.Description,
                Required = cookieAttribute.Required,
                Schema = new OpenApiSchema
                {
                    Type = JsonSchemaType.String
                }
            });
        }

        return Task.CompletedTask;
    }
}

public static class AddCookieOperationTransformerExtension
{
    public static TBuilder WithCookie<TBuilder>(this TBuilder builder, string cookieName, string? description = null, bool required = false) where TBuilder : IEndpointConventionBuilder
        => builder.WithMetadata(new WithCookieAttribute(cookieName, description, required));
}

public sealed class WithCookieAttribute(string CookieName, string? Description = null, bool Required = false) : Attribute
{
    public string CookieName { get; } = CookieName;
    public string? Description { get; } = Description;
    public bool Required { get; } = Required;
}