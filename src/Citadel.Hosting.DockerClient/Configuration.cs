using System.Net;
using Hosting.DockerClient.Factories;
using Hosting.DockerClient.Serializer;
using Hosting.DockerClient.Services;
using Microsoft.Extensions.DependencyInjection;
using Polly;
using Polly.Extensions.Http;
using Polly.Retry;
using Refit;

namespace Hosting.DockerClient;

public static class Configuration
{
    public static IServiceCollection RegisterDockerClient(this IServiceCollection services)
    {
        services.AddSingleton<DockerApiVersionState>();
        services.AddTransient<DockerApiVersionHandler>();

        services
            .AddRefitGeneratedClient<IDockerClient>(new RefitSettings()
            {
                ContentSerializer = new STJSourceGeneratorSerializer()
            })
            .ConfigureHttpClient(c =>
            {
                c.BaseAddress = new Uri("http://localhost");
            })
            .ConfigurePrimaryHttpMessageHandler(SocketFactory.CreateMessageHandler)
            .AddHttpMessageHandler<DockerApiVersionHandler>()
            .AddPolicyHandler(static request => IsSafeRead(request.Method)
                ? GetRetryPolicy()
                : Policy.NoOpAsync<HttpResponseMessage>());

        services
            .AddMemoryCache()
            .AddSingleton<IDockerTransport, DockerTransport>()
            .AddSingleton<IDockerConnection, DockerConnection>()
            .AddSingleton<ICacheService, CacheService>()
            .AddSingleton<IImageService, ImageService>()
            .AddSingleton<IStackService, StackService>()
            .AddSingleton<IStreamService, StreamService>()
            .AddSingleton<IVolumeService, VolumeService>()
            .AddSingleton<INetworkService, NetworkService>()
            .AddSingleton<ISwarmService, SwarmService>()
            .AddSingleton<ICommandExecutor, CommandExecutor>()
            .AddSingleton<IHostDiskUsageProvider, HostDiskUsageProvider>()
            .AddSingleton<IDockerStorageUsageProvider, DockerStorageUsageProvider>()
            .AddSingleton<IPlatformService, PlatformService>()
            .AddSingleton<IContainerService, ContainerService>()
            .AddSingleton<IDeploymentService, DeploymentService>()
            .AddSingleton<IMonitorEventsService, MonitorEventsService>()
            .AddHostedService(sp => (MonitorEventsService)sp.GetRequiredService<IMonitorEventsService>());

        return services;
    }

    public static AsyncRetryPolicy<HttpResponseMessage> GetRetryPolicy()
    {
        var jitter = new Random();
        return HttpPolicyExtensions
            .HandleTransientHttpError()
            .OrResult(msg => msg.StatusCode == HttpStatusCode.TooManyRequests)
            .WaitAndRetryAsync(
                retryCount: 3,
                sleepDurationProvider: attempt =>
                {
                    var backoff = TimeSpan.FromMilliseconds(200 * Math.Pow(2, attempt - 1));
                    var jitterMs = TimeSpan.FromMilliseconds(jitter.Next(0, 100));
                    return backoff + jitterMs;
                },
                onRetry: (outcome, timespan, attempt, context) =>
                {
                    Console.WriteLine(
                        $"[Polly] Retry {attempt} after {timespan.TotalMilliseconds:F0}ms " +
                        $"due to {outcome.Exception?.Message ?? outcome.Result?.StatusCode.ToString()}"
                    );
                }
            );
    }

    private static bool IsSafeRead(HttpMethod method) =>
        method == HttpMethod.Get || method == HttpMethod.Head || method == HttpMethod.Options;
}
