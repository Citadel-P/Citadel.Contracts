using Hosting.DockerClient.Factories;
using Hosting.DockerClient.Serializer;
using Hosting.DockerClient.Services;
using Microsoft.Extensions.DependencyInjection;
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
            .AddSingleton<IMonitorEventsService, MonitorEventsService>();

        return services;
    }
}
