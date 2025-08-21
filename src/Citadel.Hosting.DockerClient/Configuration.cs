using System.Net;
using Hosting.Common.ObjectPoolManager.Policies;
using Hosting.DockerClient.Compose.Planner;
using Hosting.DockerClient.Factories;
using Hosting.DockerClient.Models.Containers;
using Hosting.DockerClient.Models.Platforms;
using Hosting.DockerClient.Serializer;
using Hosting.DockerClient.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.ObjectPool;
using Polly;
using Polly.Extensions.Http;
using Polly.Retry;
using Refit;

namespace Hosting.DockerClient;

public static class Configuration
{
    public static IServiceCollection RegisterDockerClient(this IServiceCollection services)
    {
        services
            .AddRefitClient<IDockerClient>(new RefitSettings()
            {
                ContentSerializer = new STJSourceGeneratorSerializer()
            })
            .ConfigureHttpClient(c =>
            {
                c.BaseAddress = new Uri("http://localhost");
            })
            .ConfigurePrimaryHttpMessageHandler(SocketFactory.CreateMessageHandler)
            .AddPolicyHandler(GetRetryPolicy());

        services
            .AddMemoryCache()
            .AddSingleton<ICacheService, CacheService>()
            .AddSingleton<IImageService, ImageService>()
            .AddSingleton<IStreamService, StreamService>()
            .AddSingleton<IVolumeService, VolumeService>()
            .AddSingleton<INetworkService, NetworkService>()
            .AddSingleton<IPlatformService, PlatformService>()
            .AddSingleton<IContainerService, ContainerService>()
            .AddSingleton<IMonitorEventsService, MonitorEventsService>()
            .AddSingleton<IDeploymentPlanner, DeploymentPlanner>()
            .AddSingleton<IPooledObjectPolicy<ContainerResult>, ObjectPoolPolicy<ContainerResult>>()
            .AddSingleton<IPooledObjectPolicy<PlatformStatResult>, ObjectPoolPolicy<PlatformStatResult>>()
            .AddSingleton<IPooledObjectPolicy<Dictionary<string, List<string>>>, DictionaryPooledPolicy<string, List<string>>>()
            .AddSingleton<IPooledObjectPolicy<Dictionary<string, ContainerStatResult>>, DictionaryPooledPolicy<string, ContainerStatResult>>();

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
}
