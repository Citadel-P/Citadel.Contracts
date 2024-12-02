using System.Text.Json.Serialization;
using Hosting.Extensions;
using Hosting.Extensions.OpenApi;
using Hosting.Middlewares;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Hosting.Converters;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;
using Serilog;
using System.Reflection;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Hosting;

public static class DTWebApplicationBuilder
{
    /// <summary>
    /// Create the <see cref="WebApplication"/> instance
    /// </summary>
    public static void Create(
        string[] args,
        DTWebApplicationOptions? options = null)
    {
        WebApplication
                .CreateBuilder(args)
                .WithSerilog()
                .AddServices(options)
                .Build()
                .Configure(options)
                .Run();
    }

    internal static WebApplicationBuilder AddServices(this WebApplicationBuilder builder, DTWebApplicationOptions? dtOptions = null)
    {
        builder.Services
            .AddOptions()
            .AddRouting(options =>
            {
                // Kestrel still accept case-insensitive URLs
                options.LowercaseUrls = true;
                options.LowercaseQueryStrings = true;
            })
            .AddControllers(options =>
            {
                options.Filters.Add(new ProducesResponseTypeAttribute(typeof(ProblemDetails), 500));
            })
            .AddJsonOptions(options =>
            {
                dtOptions?.WithAdditionalJsonOptions?.Invoke(options);
                options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
                options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
                options.JsonSerializerOptions.Converters.Add(new DatetimeOffsetConverter());
                options.JsonSerializerOptions.Converters.Add(new DatetimeConverter());
            });

        builder.Services
            .AddApiVersion()
            .AddProblemDetails()
            .AddHttpContextAccessor()
            .AddMvcCore();

        builder.Services.AddSwaggerService(dtOptions?.MainAssembly, dtOptions?.WithAdditionalSwaggerOptions);
        dtOptions?.WithServices?.Invoke(builder);
        return builder;
    }

    internal static WebApplication Configure(this WebApplication app, DTWebApplicationOptions? dtOptions = null)
    {
        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
        }

        app.UseHttpsRedirection();
        app.UseStaticFiles();

        app.ConfigureSwagger();
        app.UseMiddleware<UnhandledExceptionMiddleware>();

        dtOptions?.Configure?.Invoke(app);
        return app;
    }

    internal static WebApplicationBuilder WithSerilog(this WebApplicationBuilder builder)
    {
        builder.Host.UseSerilog((hostingContext, loggerConfiguration) => loggerConfiguration.ReadFrom.Configuration(hostingContext.Configuration));
        return builder;
    }
}

public class DTWebApplicationOptions
{
    public DTWebApplicationOptions()
    {
        MainAssembly = Assembly.GetCallingAssembly();
    }

    internal Assembly MainAssembly { get; }

    /// <summary>
    /// Adds services to the container
    /// </summary>
    public Action<WebApplicationBuilder>? WithServices { get; init; }

    /// <summary>
    /// Configures the HTTP request pipeline
    /// </summary>
    public Action<WebApplication>? Configure { get; init; }

    /// <summary>
    /// Additional swagger options if any
    /// </summary>
    public Action<JsonOptions>? WithAdditionalJsonOptions { get; init; }

    /// <summary>
    /// Additional json options if any
    /// </summary>
    public Action<SwaggerGenOptions>? WithAdditionalSwaggerOptions { get; init; }
}