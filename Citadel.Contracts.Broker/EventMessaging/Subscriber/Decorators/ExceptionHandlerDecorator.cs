using System.ComponentModel.DataAnnotations;
using EasyNetQ.AutoSubscribe;
using EasyNetQ.Logging;

namespace Contracts.Broker.EventMessaging.Subscriber.Decorators;

/// <summary>
/// Decorator for interception and logging validation exceptions
/// </summary>
internal sealed class ExceptionHandlerDecorator<T>(IConsumeAsync<T> decoratee, ILogger<ExceptionHandlerDecorator<T>> logger) : IConsumeAsync<T> where T : class
{
    /// <inheritdoc cref="IConsume.Consume"/>
    public async Task ConsumeAsync(T message, CancellationToken cancellationToken = default)
    {
        try
        {
            await decoratee.ConsumeAsync(message, cancellationToken);
        }
        catch (ValidationException ex)
        {
            logger.Error(ex, "{Message}", ex.Message);
        }
    }
}
