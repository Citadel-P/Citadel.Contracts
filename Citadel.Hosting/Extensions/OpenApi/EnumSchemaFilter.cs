using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Hosting.Extensions.OpenApi;

/// <summary>
/// Publish enumeration values as strings instead of integers
/// </summary>
internal sealed class EnumSchemaFilter : ISchemaFilter
{
    public void Apply(OpenApiSchema schema, SchemaFilterContext context)
    {
        var type = context.Type;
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
    }
}