using System.Text.Json.Serialization;
using Hosting.Middlewares;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Hosting.Converters;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;
using Serilog;
using System.Reflection;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Mvc.Infrastructure;

namespace Hosting;

public static class CitadelWebApplicationBuilder
{
    /// <summary>
    /// Create the <see cref="WebApplication"/> instance
    /// </summary>
    public static void Create(
        string[] args,
        CitadelWebApplicationOptions? options = null)
    {
        WebApplication
                .CreateSlimBuilder(args)
                .WithSerilog()
                .AddServices(options)
                .Build()
                .Configure(options)
                .Run();
    }

    internal static WebApplicationBuilder AddServices(this WebApplicationBuilder builder, CitadelWebApplicationOptions? dtOptions = null)
    {
        builder.Services
            .AddOptions()
            .ConfigureHttpJsonOptions(cfg =>
            {
                dtOptions?.WithAdditionalJsonOptions?.Invoke(cfg);
                cfg.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
                cfg.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
                cfg.SerializerOptions.Converters.Add(new DatetimeOffsetConverter());
                cfg.SerializerOptions.Converters.Add(new DatetimeConverter());
            })
            .AddProblemDetails()
            .AddHttpContextAccessor()
            .AddSingleton<ProblemDetailsFactory, DefaultProblemDetailsFactory>();

        
        dtOptions?.WithServices?.Invoke(builder);
        return builder;
    }

    internal static WebApplication Configure(this WebApplication app, CitadelWebApplicationOptions? dtOptions = null)
    {
        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
        }

        app.UseHttpsRedirection();
        app.UseStaticFiles();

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
    /// Additional swagger options if any
    /// </summary>
    public Action<JsonOptions>? WithAdditionalJsonOptions { get; init; }

}