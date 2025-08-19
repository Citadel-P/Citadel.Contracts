using System.Net;
using Hosting.Common.ObjectPoolManager.Policies;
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
            .AddSingleton<IPooledObjectPolicy<ContainerResult>, ObjectPoolPolicy<ContainerResult>>()
            .AddSingleton<IPooledObjectPolicy<PlatformStatResult>, ObjectPoolPolicy<PlatformStatResult>>()
            .AddSingleton<IPooledObjectPolicy<Dictionary<string, List<string>>>, DictionaryPooledPolicy<string, List<string>>>()
            .AddSingleton<IPooledObjectPolicy<Dictionary<string, ContainerStatResult>>, DictionaryPooledPolicy<string, ContainerStatResult>>();

        return services;
    }

    // Certain Docker API calls (e.g., immediately after starting or creating a container)
    // can return 404 NotFound due to the daemon not yet exposing the container state
    // across all subsystems. This is a transient condition, not a real "does not exist" error,
    // so we retry on 404 responses to give Docker time to catch up.
    public static AsyncRetryPolicy<HttpResponseMessage> GetRetryPolicy()
    {
        return HttpPolicyExtensions
            .HandleTransientHttpError()
            .OrResult(msg => msg.StatusCode == HttpStatusCode.NotFound)
            .WaitAndRetryAsync(
                retryCount: 3,
                sleepDurationProvider: attempt => TimeSpan.FromMilliseconds(200 * attempt),
                onRetry: (outcome, timespan, attempt, context) =>
                {
                    Console.WriteLine($"Retry {attempt} after {timespan.TotalMilliseconds}ms due to {outcome.Result?.StatusCode}");
                }
            );
    }
}
