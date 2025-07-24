using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using System.Text.Json.Nodes;

namespace Hosting.OpenApi;

public class EnumSchemaFilter : IOpenApiSchemaTransformer
{
    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        var type = context.JsonTypeInfo.Type;
        if (type.IsEnum)
        {
            schema.Format = null;
            if (schema.Enum is not null)
            {
                schema.Enum.Clear();
            }
            else schema.Enum = [];
            schema.Type = JsonSchemaType.String;
            foreach (var enumValueInString in Enum.GetNames(type))
            {
                schema.Enum.Add(JsonValue.Create(enumValueInString));
            }
        }

        return Task.CompletedTask;
    }

}
