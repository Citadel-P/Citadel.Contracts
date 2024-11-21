using System.Text;
using System.Reflection;
using Asp.Versioning.ApiExplorer;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;
using Microsoft.AspNetCore.Mvc.Controllers;

namespace Hosting.Extensions.OpenApi;

/// <summary>
/// Extensions to manage the Swagger configuration.
/// </summary>
internal static class SwaggerExtensions
{
    internal const string ModuleFullName = "Citadel";
    internal const string ModuleShortName = "DT";
    internal const string LicenseType = "MIT License";
    internal static readonly Uri CitadelUri = new UriBuilder("https", "www.test.com").Uri;

    /// <summary>
    /// Extensions to manage the Swagger configuration.
    /// </summary>
    /// <param name="services"><see cref="IServiceCollection"/></param>
    public static IServiceCollection AddSwaggerService(this IServiceCollection services, Assembly assembly, Action<SwaggerGenOptions>? additionalOptions)
    {
        services.AddTransient<IConfigureOptions<SwaggerGenOptions>, ConfigureSwaggerOptions>();
        services.AddSwaggerGen(options =>
        {
            var fileName = assembly.GetName().Name + ".xml";
            var filePath = Path.Combine(AppContext.BaseDirectory, fileName);

            options.SchemaFilter<EnumSchemaFilter>();
            options.OperationFilter<ProblemDetailDocumentFilter>();
            options.OperationFilter<ProducesResponseHeaderOperationProcessor>();

            // Integrate xml comments
            options.IncludeXmlComments(filePath);
            options.CustomOperationIds(apiDescription =>
                apiDescription.TryGetMethodInfo(out MethodInfo methodInfo)
                    ? ((ControllerActionDescriptor)apiDescription.ActionDescriptor).ControllerName + "_" + methodInfo.Name
                    : null);

            additionalOptions?.Invoke(options);
        });

        return services;
    }

    /// <summary>
    /// Configure the swagger.
    /// </summary>
    /// <param name="app"></param>
    internal static void ConfigureSwagger(this IApplicationBuilder app)
    {
        app.UseSwagger();
        app.UseSwaggerUI(options =>
        {
            // build a swagger endpoint for each discovered API version
            foreach (var description in ((WebApplication)app).DescribeApiVersions())
            {
                var url = $"/swagger/{description.GroupName}/swagger.json";
                var name = description.GroupName.ToUpperInvariant();
                options.SwaggerEndpoint(url, name);
            }
            options.EnableDeepLinking();
            options.DisplayOperationId();
            options.DisplayRequestDuration();
            options.InjectStylesheet("../../swagger-ui/custom.css");
        });
    }
}

/// <summary>
/// Configures the Swagger generation options.
/// </summary>
/// <remarks>This allows API versioning to define a Swagger document per API version after the
/// <see cref="IApiVersionDescriptionProvider"/> service has been resolved from the service container.</remarks>
internal sealed class ConfigureSwaggerOptions(IApiVersionDescriptionProvider provider) : IConfigureOptions<SwaggerGenOptions>
{
    /// <inheritdoc />
    public void Configure(SwaggerGenOptions options)
    {
        foreach (var description in provider.ApiVersionDescriptions)
        {
            options.SwaggerDoc(description.GroupName, CreateInfoForApiVersion(description));
        }
    }

    private static OpenApiInfo CreateInfoForApiVersion(ApiVersionDescription description)
    {
        var info = new OpenApiInfo()
        {
            Title = $"{SwaggerExtensions.ModuleShortName} RESTful API",
            Version = description.ApiVersion.ToString(),
            Contact = new OpenApiContact() { Name = $"{SwaggerExtensions.ModuleFullName} Support", Url = SwaggerExtensions.CitadelUri },
            License = new OpenApiLicense() { Name = SwaggerExtensions.LicenseType, Url = SwaggerExtensions.CitadelUri }
        };

        var desc = new StringBuilder($"{SwaggerExtensions.ModuleFullName} Platform - {SwaggerExtensions.ModuleShortName} Backend Module RESTful.");
        if (description.IsDeprecated)
        {
            desc.Append(" This API version has been deprecated.");
        }

        info.Description = desc.ToString();

        return info;
    }
}