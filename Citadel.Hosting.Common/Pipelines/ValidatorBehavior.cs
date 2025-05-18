using FluentValidation;
using Hosting.Common.ErrorTypes;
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

                return GenericDispatcher<TResponse>.HandleError(error);
            }
        }

        return await next(message, cancellationToken);
    }
}
