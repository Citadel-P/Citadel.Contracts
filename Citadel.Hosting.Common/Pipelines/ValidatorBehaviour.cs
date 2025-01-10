using FluentValidation;
using Hosting.Common.ErrorTypes;
using LightResults;
using Mediator;

namespace Hosting.Common.Pipelines;

public sealed class ValidatorBehaviour<TMessage, TResponse>(IValidator<TMessage>? validator = null)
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
                var validationErrors = new Dictionary<string, string[]>();
                foreach (var err in result.Errors)
                {
                    if (validationErrors.TryGetValue(err.PropertyName, out string[]? value))
                    {
                        validationErrors[err.PropertyName] = [.. value, err.ErrorMessage];
                    }
                    else
                    {
                        validationErrors[err.PropertyName] = [err.ErrorMessage];
                    }
                }
                var error = new BadRequestError("Bad request", validationErrors.ToDictionary(
                                        s => s.Key,
                                        s => (object)s.Value));

                if (typeof(TResponse).IsGenericType && typeof(TResponse).GetGenericTypeDefinition() == typeof(Result<>))
                {
                    var resultType = typeof(TResponse).GetGenericArguments()[0];

                    var failMethod = typeof(Result)
                            .GetMethods()
                            .FirstOrDefault(x => x.Name == "Failure" && x.IsGenericMethod && x.GetParameters().FirstOrDefault(s => s.ParameterType == typeof(IError)) != null)
                            ?.MakeGenericMethod(resultType);
                    
                    if (failMethod != null)
                    {
                        return (TResponse)failMethod.Invoke(null, [error])!;
                    }
                    else
                    {
                        return (dynamic)Result.Failure(error);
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