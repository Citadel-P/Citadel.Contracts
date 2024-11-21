using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Hosting.Extensions.OpenApi;

internal class ProblemDetailDocumentFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        foreach (var response in operation.Responses)
        {
            if (int.TryParse(response.Key, out int statusCode) && statusCode >= 400)
            {
                var mediaType = response.Value.Content.FirstOrDefault().Value;
                response.Value.Content.Clear();
                response.Value.Content[Constants.Api.ProblemContentType] = mediaType;
            }
        }
    }
}