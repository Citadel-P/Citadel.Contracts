using EasyNetQ.AutoSubscribe;
using Microsoft.Extensions.DependencyInjection;

namespace Contracts.Broker.EventMessaging.Subscriber;

/// <summary>
/// Message dispatcher allows to resolve Consumers from the MS DI container
/// <see cref="https://github.com/EasyNetQ/EasyNetQ/wiki/Auto-Subscriber#using-an-ioc-container-with-autosubscriber"/>
/// </summary>
internal class MessageDispatcher(IServiceProvider container) : IAutoSubscriberMessageDispatcher
{
    void IAutoSubscriberMessageDispatcher.Dispatch<TMessage, TConsumer>(TMessage message, CancellationToken cancellationToken)
    {
        throw new NotImplementedException();
    }

    async Task IAutoSubscriberMessageDispatcher.DispatchAsync<TMessage, TConsumer>(TMessage message, CancellationToken cancellationToken)
    {
        await using var scope = container.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IConsumeAsync<TMessage>>().ConsumeAsync(message, cancellationToken);
    }
}