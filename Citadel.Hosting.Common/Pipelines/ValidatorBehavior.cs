using System.Reflection;
using FluentValidation;
using Hosting.Common.ErrorTypes;
using LightResults;
using Mediator;

namespace Hosting.Common.Pipelines;

public sealed class ValidatorBehavior<TMessage, TResponse>(IValidator<TMessage>? validator = null)
    : IPipelineBehavior<TMessage, TResponse>
        where TMessage : notnull, IMessage
{
    public async ValueTask<TResponse> Handle(TMessage message, CancellationToken cancellationToken, MessageHandlerDelegate<TMessage, TResponse> next)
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

                if (typeof(TResponse).IsGenericType && typeof(TResponse).GetGenericTypeDefinition() == typeof(Result<>))
                {
                    var resultType = typeof(TResponse).GetGenericArguments()[0];
                    if (FailureMethod is not null)
                    {
                        var genericFailureMethod = FailureMethod.MakeGenericMethod(resultType);
                        return (TResponse)genericFailureMethod.Invoke(null, [error])!;
                    }
                }
                else if (typeof(TResponse) == typeof(Result))
                {
                    return (dynamic)Result.Failure(error);
                }

                throw new InvalidOperationException("Unsupported response type for validation errors.");
            }
        }

        return await next(message, cancellationToken);
    }

    private static readonly MethodInfo? FailureMethod = typeof(Result)
        .GetMethods()
        .FirstOrDefault(x => x.Name == "Failure" && x.IsGenericMethod &&
                             x.GetParameters().Any(p => p.ParameterType == typeof(IError)));

}