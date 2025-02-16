using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi.Models;

namespace Hosting.OpenApi;

public sealed class AddCookieOperationTransformer : IOpenApiOperationTransformer
{
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        if (context.Description.ActionDescriptor.EndpointMetadata.FirstOrDefault(s => s.GetType() == typeof(WithCookieAttribute)) is not WithCookieAttribute cookieAttribute)
            return Task.CompletedTask;

        operation.Parameters ??= [];

        operation.Parameters.Add(new OpenApiParameter
        {
            Name = cookieAttribute.CookieName,
            In = ParameterLocation.Cookie,
            Description = cookieAttribute.Description,
            Required = cookieAttribute.Required,
            Schema = new OpenApiSchema
            {
                Type = "string"
            }
        });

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