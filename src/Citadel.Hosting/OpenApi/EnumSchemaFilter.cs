using System.Reflection;
using System.Runtime.Serialization;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Hosting.OpenApi;

public class EnumSchemaFilter : IOpenApiSchemaTransformer
{
    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        var type = context.JsonTypeInfo.Type;
        if (!type.IsEnum)
            return Task.CompletedTask;

        schema.Format = null;
        schema.Type = JsonSchemaType.String;

        schema.Enum?.Clear();
        schema.Enum ??= [];

        foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            string? name = null;
            
            // 1. JsonStringEnumMemberNameAttribute
            var jsonName = field.GetCustomAttribute<JsonStringEnumMemberNameAttribute>()?.Name;
            if (!string.IsNullOrWhiteSpace(jsonName))
            {
                name = jsonName;
            }
            else
            {
                // 2. EnumMemberAttribute
                var enumMember = field.GetCustomAttribute<EnumMemberAttribute>()?.Value;
                if (!string.IsNullOrWhiteSpace(enumMember))
                {
                    name = enumMember;
                }
                else
                {
                    // 3. Fallback to plain field name
                    name = field.Name;
                }
            }
            schema.Enum.Add(JsonValue.Create(name));
        }
        return Task.CompletedTask;
    }
}
