using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;

namespace Hosting.OpenApi;

public class EnumSchemaFilter : IOpenApiSchemaTransformer
{
    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        var type = context.JsonTypeInfo.Type;
        if (type.IsEnum)
        {
            schema.Format = null;
            schema.Type = "string";
            schema.Enum.Clear();
            foreach (var enumValueInString in Enum.GetNames(type))
            {
                schema.Enum.Add(new OpenApiString(enumValueInString));
            }
        }

        return Task.CompletedTask;
    }
}
