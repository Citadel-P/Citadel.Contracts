using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using System.Text.Json.Nodes;

namespace Hosting.OpenApi;

public class ServerTransformer(IHttpContextAccessor httpContextAccessor) : IOpenApiDocumentTransformer
{
    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        var httpRequest = httpContextAccessor?.HttpContext?.Request;
        if (httpRequest is not null)
        {
            document.Servers =
                [
                    new OpenApiServer
                    {
                        Url = $"{httpRequest.Scheme}://{httpRequest.Host.Value}"
                    }
                ];
        }
        return Task.CompletedTask;
    }
}
