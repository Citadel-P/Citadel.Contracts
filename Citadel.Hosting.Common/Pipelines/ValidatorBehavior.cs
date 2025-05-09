using System.Collections.Concurrent;
using System.Reflection;
using FluentValidation;
using Hosting.Common.ErrorTypes;
using LightResults;
using Mediator;

namespace Hosting.Common.Pipelines;

public sealed class ValidatorBehavior<TMessage, TResponse>(IValidator<TMessage>? validator = null) : IPipelineBehavior<TMessage, TResponse>
    where TMessage : notnull, IMessage
{
    public async ValueTask<TResponse> Handle(TMessage message, MessageHandlerDelegate<TMessage, TResponse> next, CancellationToken cancellationToken)
    {
        if (validator is not null)
        {
            var validationResult = await validator.ValidateAsync(message, cancellationToken);
            if (!validationResult.IsValid)
            {
                var validationErrors = validationResult.Errors
                    .GroupBy(e => e.PropertyName)
                    .ToDictionary(
                        group => group.Key,
                        group => group.Select(e => e.ErrorMessage).ToArray()
                    );

                var error = new BadRequestError("Bad request", validationErrors.ToDictionary(
                    kvp => kvp.Key,
                    kvp => (object)kvp.Value
                ));

                return HandleValidationError(error);
            }
        }

        return await next(message, cancellationToken);
    }

    private static TResponse HandleValidationError(IError error)
    {
        if (typeof(TResponse) == typeof(Result))
            return (TResponse)(object)Result.Failure(error);

        if (typeof(TResponse).IsGenericType &&
            typeof(TResponse).GetGenericTypeDefinition() == typeof(Result<>))
        {
            Type innerType = typeof(TResponse).GetGenericArguments()[0];

            return GenericDispatcher.Dispatch(innerType, error);
        }

        throw new InvalidOperationException($"Unsupported response type for validation: {typeof(TResponse)}");
    }

    private static class GenericDispatcher
    {
        private static readonly ConcurrentDictionary<Type, Func<IError, TResponse>> Cache = [];

        public static TResponse Dispatch(Type type, IError error)
        {
            var factory = Cache.GetOrAdd(type, CreateFactory);
            return factory(error);
        }

        private static Func<IError, TResponse> CreateFactory(Type type)
        {
            var method = typeof(GenericDispatcher).GetMethod(nameof(CreateTyped), BindingFlags.NonPublic | BindingFlags.Static)!;
            var generic = method.MakeGenericMethod(type);
            return (Func<IError, TResponse>)generic.Invoke(null, null)!;
        }

        private static Func<IError, TResponse> CreateTyped<T>()
        {
            return error => (TResponse)(object)Result.Failure<T>(error)!;
        }
    }
}
