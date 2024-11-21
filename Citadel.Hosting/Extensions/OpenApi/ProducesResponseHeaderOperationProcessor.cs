using System.Globalization;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;
using System.Reflection;

namespace Hosting.Extensions.OpenApi;

internal class ProducesResponseHeaderOperationProcessor : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var headerAttribute = context.MethodInfo.GetCustomAttribute<ProducesResponseHeaderAttribute>();
        if (headerAttribute is null)
        {
            return;
        }

        var statusCode = headerAttribute.StatusCode.ToString(CultureInfo.InvariantCulture);
        var response = operation.Responses[statusCode];
        var header = new OpenApiHeader
        {
            Description = headerAttribute.Description,
            Schema = new OpenApiSchema()
            {
                Type = "string"
            }
        };

        response.Headers.Add(headerAttribute.Name, header);
    }
}