using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Hosting.Common.Converters;
using Hosting.Common.ObjectPoolManager;
using Hosting.Middlewares;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.ObjectPool;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Compact;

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

        builder.Services
            .AddSingleton<IObjectPoolManager, ObjectPoolManager>()
            .AddSingleton<ObjectPoolProvider, DefaultObjectPoolProvider>();

        options?.WithServices?.Invoke(builder);
        return builder;
    }

    internal static WebApplication Configure(this WebApplication app, CitadelWebApplicationOptions? options = null)
    {
        if (app.Environment.IsDevelopment())
        {
            app.UseStaticFiles(); // for Swagger UI
        }

        app.UseMiddleware<UnhandledExceptionMiddleware>();
        options?.Configure?.Invoke(app);
        return app;
    }

    internal static WebApplicationBuilder WithSerilog(this WebApplicationBuilder builder)
    {
        var logLevel = builder.Environment.IsDevelopment() ? LogEventLevel.Information : LogEventLevel.Warning;

        LoggerConfiguration Configure(LoggerConfiguration config) =>
            config.MinimumLevel.Is(logLevel)
                  .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
                  .MinimumLevel.Override("System", LogEventLevel.Warning)
                  .MinimumLevel.Override("Serilog", LogEventLevel.Warning)
                  .MinimumLevel.Override("Refit", LogEventLevel.Warning)
                  .WriteTo.Console(new CompactJsonFormatter());

        // Early static logger for startup logs
        Log.Logger = Configure(new LoggerConfiguration()).CreateLogger();

        // Hook into ASP.NET Core pipeline
        builder.Host.UseSerilog((_, _, loggerConfiguration) =>
        {
            Configure(loggerConfiguration);
        });

        return builder;
    }
}

public class CitadelWebApplicationOptions
{
    public CitadelWebApplicationOptions()
    {
        MainAssembly = Assembly.GetExecutingAssembly();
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