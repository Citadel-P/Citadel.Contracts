using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi.Models;

namespace Hosting.OpenApi;

public class ProblemDetailDocumentFilter : IOpenApiOperationTransformer
{
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        operation.Responses.Add("500", new OpenApiResponse { Description = "Internal server error" });
        foreach (var response in operation.Responses)
        {
            if (int.TryParse(response.Key, out int statusCode) && statusCode >= 400)
            {
                var mediaType = response.Value.Content.FirstOrDefault().Value;
                if (mediaType != null)
                {
                    response.Value.Content.Clear();
                    response.Value.Content["application/problem+json"] = mediaType;
                }
            }
        }

        return Task.CompletedTask;
    }
}
