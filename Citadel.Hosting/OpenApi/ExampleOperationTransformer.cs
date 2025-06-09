using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi.Models;

namespace Hosting.OpenApi;

public class ExampleOperationTransformer : IOpenApiOperationTransformer
{
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        if (operation.RequestBody == null)
        {
            return Task.CompletedTask; // No request body, so nothing to add examples to
        }

        var examples = context.Description.ActionDescriptor.EndpointMetadata
            .Where(s => s.GetType() == typeof(WithExampleAttribute))
            .Cast<WithExampleAttribute>();
        if (!examples.Any())
        {
            return Task.CompletedTask;
        }

        foreach (var mediaTypeEntry in operation.RequestBody.Content)
        {
            var mediaType = mediaTypeEntry.Value;
            if (mediaType.Examples == null)
            {
                mediaType.Examples = new Dictionary<string, OpenApiExample>();
            }

            foreach (var exampleAttribute in examples)
            {
                mediaType.Examples.TryAdd(exampleAttribute.Name, exampleAttribute.Example);
            }
        }

        return Task.CompletedTask;
    }
}

public static class AddExampleOperationTransformerExtension
{
    public static TBuilder WithExample<TBuilder>(this TBuilder builder, string name, OpenApiExample example) where TBuilder : IEndpointConventionBuilder
        => builder.WithMetadata(new WithExampleAttribute(name, example));
}

public sealed class WithExampleAttribute(string Name, OpenApiExample Example) : Attribute
{
    public string Name { get; } = Name;
    public OpenApiExample Example { get; } = Example;
}