using Hosting.Common.Converters;
using Hosting.Middlewares;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting;
using Serilog.Formatting.Compact;
using Serilog.Sinks.SystemConsole.Themes;
using System.Reflection;
using System.Text.Json.Serialization;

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
            .ConfigureHttpJsonOptions(cfg =>
            {
                options?.WithJsonOptions?.Invoke(cfg);
                cfg.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
                cfg.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
                cfg.SerializerOptions.Converters.Add(new DatetimeOffsetConverter());
                cfg.SerializerOptions.Converters.Add(new DatetimeConverter());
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
            app.UseStaticFiles();
        }

        app.UseMiddleware<UnhandledExceptionMiddleware>();
        options?.Configure?.Invoke(app);
        return app;
    }

    internal static WebApplicationBuilder WithSerilog(this WebApplicationBuilder builder)
    {
        var enableAnsi = Environment.GetEnvironmentVariable("CITADEL_LOG_COLORS") == "true";

        LoggerConfiguration Configure(LoggerConfiguration config) =>
            config
                .MinimumLevel.Is(LogEventLevel.Information)
                .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
                .MinimumLevel.Override("System", LogEventLevel.Warning)
                .MinimumLevel.Override("Serilog", LogEventLevel.Warning)
                .MinimumLevel.Override("Refit", LogEventLevel.Warning)
                 .WriteTo.Async(wt => wt.Console(
                     theme: AnsiConsoleTheme.Sixteen,
                     applyThemeToRedirectedOutput: enableAnsi)
                 );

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
    public Action<JsonOptions>? WithJsonOptions { get; init; }
}