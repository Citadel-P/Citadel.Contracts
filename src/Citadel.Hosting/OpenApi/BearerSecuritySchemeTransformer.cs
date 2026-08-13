using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Hosting.OpenApi;

public sealed class BearerSecuritySchemeTransformer(IAuthenticationSchemeProvider authenticationSchemeProvider) : IOpenApiDocumentTransformer
{
    public async Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        var authenticationSchemes = await authenticationSchemeProvider.GetAllSchemesAsync();
        const string citadelBearerScheme = "CitadelBearer";
        var bearerSchemeName = authenticationSchemes.Any(authScheme => authScheme.Name == citadelBearerScheme)
            ? citadelBearerScheme
            : authenticationSchemes.Any(authScheme => authScheme.Name == JwtBearerDefaults.AuthenticationScheme)
                ? JwtBearerDefaults.AuthenticationScheme
                : null;
        if (bearerSchemeName is not null)
        {
            var requirements = new Dictionary<string, IOpenApiSecurityScheme>
            {
                [bearerSchemeName] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.Http,
                    In = ParameterLocation.Header,
                    BearerFormat = "Citadel JWT or cit_sa_ Service Account token",
                    Description = "Use a Citadel User JWT or Service Account bearer token in the Authorization header.",
                    Name = "Authorization",
                    Scheme = "bearer",
                }
            };
            document.Components ??= new OpenApiComponents();
            document.Components.SecuritySchemes = requirements;

            foreach (var operation in document.Paths.Values.SelectMany(path => path.Operations ?? []))
            {
                // Apply padlock icon in Swagger UI if operation returns 401 or 403 status code
                if (operation.Value.Responses != null && operation.Value.Responses.Any(s => s.Key == "401" || s.Key == "403"))
                {
                    operation.Value.Security ??= [];
                    operation.Value.Security.Add(new OpenApiSecurityRequirement
                    {
                        {
                            new OpenApiSecuritySchemeReference(bearerSchemeName, document), []
                        }
                    });
                }
            }
        }
    }
}
