using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Hosting.Common.Converters;
using Hosting.Middlewares;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;

namespace Hosting;

public static class CitadelWebApplicationBuilder
{
    /// <summary>
    /// Create the <see cref="WebApplication"/> instance
    /// </summary>
    public static async Task Create(
        string[] args,
        CitadelWebApplicationOptions? options = null)
    {
        await WebApplication
                .CreateSlimBuilder(args)
                .WithSerilog()
                .AddServices(options)
                .Build()
                .Configure(options)
                .RunAsync();
    }

    internal static WebApplicationBuilder AddServices(this WebApplicationBuilder builder, CitadelWebApplicationOptions? options = null)
    {
        builder.Services
            .AddOptions()
            .ConfigureHttpJsonOptions(cfg => // For response serialization
            {
                options?.WithJsonResponseOptions?.Invoke(cfg);
                cfg.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
                cfg.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
                cfg.SerializerOptions.Converters.Add(new DatetimeOffsetConverter());
                cfg.SerializerOptions.Converters.Add(new DatetimeConverter());
            })
            .Configure<Microsoft.AspNetCore.Mvc.JsonOptions>(cfg => // for input serialization (e.g model binding)
            {
                options?.WithJsonRequestOptions?.Invoke(cfg.JsonSerializerOptions);
            })
            .AddHttpContextAccessor()
            .AddProblemDetails();

        options?.WithServices?.Invoke(builder);
        return builder;
    }

    internal static WebApplication Configure(this WebApplication app, CitadelWebApplicationOptions? options = null)
    {
        if (app.Environment.IsDevelopment())
        {
            app.UseStaticFiles(); // for swagger
        }

        app.UseMiddleware<UnhandledExceptionMiddleware>();
        options?.Configure?.Invoke(app);
        return app;
    }

    internal static WebApplicationBuilder WithSerilog(this WebApplicationBuilder builder)
    {
        builder.Host.UseSerilog((hostingContext, loggerConfiguration) => loggerConfiguration.ReadFrom.Configuration(hostingContext.Configuration));
        return builder;
    }
}

public class CitadelWebApplicationOptions
{
    public CitadelWebApplicationOptions()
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
    /// Additional json response options if any
    /// </summary>
    public Action<JsonOptions>? WithJsonResponseOptions { get; init; }

    /// <summary>
    /// Additional json request options if any
    /// </summary>
    public Action<JsonSerializerOptions>? WithJsonRequestOptions { get; init; }    
}