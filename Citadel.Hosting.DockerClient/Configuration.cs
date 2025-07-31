using Hosting.Common.ObjectPoolManager.Policies;
using Hosting.DockerClient.Factories;
using Hosting.DockerClient.Models.Containers;
using Hosting.DockerClient.Models.Platforms;
using Hosting.DockerClient.Serializer;
using Hosting.DockerClient.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.ObjectPool;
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
            .ConfigurePrimaryHttpMessageHandler(SocketFactory.CreateMessageHandler);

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
}
