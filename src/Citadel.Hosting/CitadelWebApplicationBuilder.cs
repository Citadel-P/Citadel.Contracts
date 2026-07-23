using Hosting.Common.Converters;
using Hosting.Middlewares;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using Serilog.Events;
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

        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;

            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
        });

        options?.WithServices?.Invoke(builder);
        return builder;
    }

    internal static WebApplication Configure(this WebApplication app, CitadelWebApplicationOptions? options = null)
    {
        //// Order of middlewares is important here.
        //app.UseMiddleware<CspNonceMiddleware>();
        //app.UseMiddleware<HtmlIndexInterceptorMiddleware>();
        app.UseForwardedHeaders();
        app.UseDefaultFiles();
        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = ctx =>
            {
                if (ctx.File.Name.EndsWith(".js") || ctx.File.Name.EndsWith(".css"))
                {
                    ctx.Context.Response.Headers.CacheControl = "public,max-age=604800,immutable"; // 7 days
                }
            }
        });
        app.UseMiddleware<UnhandledExceptionMiddleware>();
        options?.Configure?.Invoke(app);
        app.UseRateLimiter();
        return app;
    }

    internal static WebApplicationBuilder WithSerilog(this WebApplicationBuilder builder)
    {
        LoggerConfiguration Configure(LoggerConfiguration config) =>
            config
                .MinimumLevel.Is(LogEventLevel.Information)
                .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
                .MinimumLevel.Override("System", LogEventLevel.Warning)
                .MinimumLevel.Override("Serilog", LogEventLevel.Warning)
                .MinimumLevel.Override("Refit", LogEventLevel.Warning)
                 .WriteTo.Async(wt => 
                 {
                     var useColors = builder.Configuration.GetValue<bool>("EnableLogColor");
                     wt.Console(
                             theme: useColors ? AnsiConsoleTheme.Sixteen : null,
                             applyThemeToRedirectedOutput: useColors);
                 });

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
