using EasyNetQ;

namespace Contracts.Broker.EventMessaging.Publisher;

public interface IPublisher
{
    void Publish<T>(T message, CancellationToken cancellationToken = default) where T : class, IRoutingEvent;
    void Publish<T>(T message, string topic, CancellationToken cancellationToken = default) where T : class;
    Task PublishAsync<T>(T message, CancellationToken cancellationToken = default) where T : class, IRoutingEvent;
    Task PublishAsync<T>(T message, string topic, CancellationToken cancellationToken = default) where T : class;
}

internal class Publisher(IBus bus) : IPublisher
{
    public void Publish<T>(T message, CancellationToken cancellationToken = default) where T : class, IRoutingEvent
        => bus.PubSub.Publish(message, cfg => Configuration(cfg, message.Topic), cancellationToken);

    public void Publish<T>(T message, string topic, CancellationToken cancellationToken = default) where T : class
        => bus.PubSub.Publish(message, cfg => Configuration(cfg, topic), cancellationToken);
    
    public Task PublishAsync<T>(T message, CancellationToken cancellationToken = default) where T : class, IRoutingEvent
        => bus.PubSub.PublishAsync(message, cfg => Configuration(cfg, message.Topic), cancellationToken);

    public Task PublishAsync<T>(T message, string topic, CancellationToken cancellationToken = default) where T : class
        => bus.PubSub.PublishAsync(message, cfg => Configuration(cfg, topic), cancellationToken);

    /// <summary>
    /// Configure the message that will be published
    /// Maybe it's better to use RabbitMQ policies to set the ttl directly on the queue rather than on every message
    /// </summary>
    private static void Configuration(IPublishConfiguration config, string topic)
    {
        config
            .WithTopic(topic)
            .WithExpires(TimeSpan.FromMinutes(60 * 6));
    }
}
