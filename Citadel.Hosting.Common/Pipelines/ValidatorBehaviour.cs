using FluentValidation;
using Hosting.Common.ErrorTypes;
using LightResults;
using Mediator;

namespace Hosting.Common.Pipelines;

public sealed class ValidatorBehaviour<TMessage, TResponse>(IValidator<TMessage> validator = null)
    : IPipelineBehavior<TMessage, TResponse>
        where TMessage : notnull, IMessage
{
    public async ValueTask<TResponse> Handle(TMessage message, CancellationToken cancellationToken, MessageHandlerDelegate<TMessage, TResponse> next)
    {
        if (validator is not null)
        {
            var result = await validator.ValidateAsync(message, cancellationToken);
            if (!result.IsValid)
            {
                var error = new BadRequestError("Bad request" ,result.Errors.ToDictionary(
                                        s => s.PropertyName,
                                        s => (object)s.ErrorMessage));

                if (typeof(TResponse).IsGenericType && typeof(TResponse).GetGenericTypeDefinition() == typeof(Result<>))
                {
                    var resultType = typeof(TResponse).GetGenericArguments()[0];
                    var failMethod = typeof(Result<>)
                                        .MakeGenericType(resultType)
                                        .GetMethod("Fail", [typeof(IError)]);
                    if (failMethod != null)
                    {
                        return (TResponse)failMethod.Invoke(null, [error]);
                    }
                }
                else if (typeof(TResponse) == typeof(Result))
                {
                    return (dynamic)Result.Failure(error);
                }
                else
                {
                    throw new InvalidOperationException();
                }
            }
        }

        return await next(message, cancellationToken);
    }
}