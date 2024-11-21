using EasyNetQ.AutoSubscribe;
using EasyNetQ;
using Contracts.Broker.EventMessaging.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Builder;
using System.Reflection;
using Microsoft.Extensions.Configuration;

namespace Contracts.Broker.EventMessaging.Subscriber;

/// <summary>
/// Registers the subscriber's api needed to init Rabbitmq bus
/// </summary>
public static class SubscriberModule
{
    public static IServiceCollection RegisterAutoSubscriber(this IServiceCollection services, BusConfigurationOptions busConfig)
    {
        var connection = Helpers.ConfigureBusConnection(busConfig);

        services.RegisterEasyNetQ(
            _ => connection,
            s =>
            {
                s.EnableSystemTextJson(Helpers.GetJsonSerializerOptions());
                //s.EnableConsoleLogger();
            });

        // Register decorators
        // builder.RegisterGenericDecorator(typeof(ExceptionHandlerDecorator<>), typeof(IConsumeAsync<>));
        return services;
    }

    public static WebApplication UseAutoSubscriber(this WebApplication appBuilder)
    {
        IBus bus = appBuilder.Services.GetRequiredService<IBus>();
        IConfiguration config = appBuilder.Services.GetRequiredService<IConfiguration>();

        var busConfig = config.GetSection("BusConfiguration").Get<BusConfigurationOptions>() ??
                                throw new ArgumentNullException("Broker configuration is missing.");

        var subscriber = new AutoSubscriber(bus, busConfig.Transport.ProductId)
        {
            AutoSubscriberMessageDispatcher = new MessageDispatcher(appBuilder.Services)
        };
        subscriber.SubscribeAsync(Assembly.GetCallingAssembly().GetTypes());

        appBuilder.Lifetime.ApplicationStopped.Register(bus.Dispose);
        return appBuilder;
    }
}