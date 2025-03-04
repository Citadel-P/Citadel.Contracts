using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi.Models;

namespace Hosting.OpenApi;

public class ExampleOperationTransformer : IOpenApiOperationTransformer
{
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var examples = context.Description.ActionDescriptor.EndpointMetadata.Where(s => s.GetType() == typeof(WithExampleAttribute));
        
        foreach (var example in examples.Cast<WithExampleAttribute>())
        {
            operation
                .RequestBody.Content["application/json"]
                .Examples.Add(example.Name, example.Example);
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