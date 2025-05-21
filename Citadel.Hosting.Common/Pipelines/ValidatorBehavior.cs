using FluentValidation;
using Hosting.Common.ErrorTypes;
using Hosting.Common.Pipelines.Interfaces;
using Mediator;

namespace Hosting.Common.Pipelines;

public sealed class ValidatorBehavior<TMessage, TResponse>(IValidatorMetadataProvider validatorProvider, IErrorFactoryProvider errorFactoryProvider) : IPipelineBehavior<TMessage, TResponse>
    where TMessage : notnull, IMessage
{
    public async ValueTask<TResponse> Handle(TMessage message, MessageHandlerDelegate<TMessage, TResponse> next, CancellationToken cancellationToken)
    {
        var validator = validatorProvider.ResolveValidator(message) as IValidator<TMessage>;
        if (validator is not null)
        {
            var result = await validator.ValidateAsync(message, cancellationToken);
            if (!result.IsValid)
            {
                var errors = result.Errors
                    .GroupBy(e => e.PropertyName)
                    .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray());

                var error = new BadRequestError("Validation failed", errors.ToDictionary(kvp => kvp.Key, kvp => (object)kvp.Value));
                return (TResponse)errorFactoryProvider.CreateErrorResult(typeof(TMessage), error);
            }
        }

        return await next(message, cancellationToken);
    }
}
