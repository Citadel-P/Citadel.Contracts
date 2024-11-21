using EasyNetQ;
using Microsoft.Extensions.DependencyInjection;
using Contracts.Broker.EventMessaging.Options;

namespace Contracts.Broker.EventMessaging.Publisher;

public static class PublisherModule
{
    public static void RegisterPublisher(this IServiceCollection services, BusConfigurationOptions busConfig)
    {
        _ = busConfig ?? throw new ArgumentNullException(nameof(busConfig));
        var connection = Helpers.ConfigureBusConnection(busConfig);

        services.RegisterEasyNetQ(
            _ => connection,
            s =>
            {
                s.EnableSystemTextJson(Helpers.GetJsonSerializerOptions());
                //s.EnableConsoleLogger();
            });

        services.AddSingleton<IPublisher, Publisher>();
    }
}
