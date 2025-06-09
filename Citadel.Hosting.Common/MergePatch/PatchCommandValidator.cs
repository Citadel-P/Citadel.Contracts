using System.Linq.Expressions;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using FluentValidation;

namespace Hosting.Common.MergePatch;

public abstract class PatchCommandValidator<TCommand, TModel> : AbstractValidator<TCommand>
{
    protected PatchCommandValidator(Expression<Func<TCommand, JsonMergePatchDocument<TModel>>> patchSelector, JsonTypeInfo<TModel> jsonTypeInfo, IValidator<TModel> modelValidator)
    {
        RuleFor(patchSelector)
            .NotNull()
            .WithMessage("Patch cannot be null.");

        RuleFor(x => x)
            .Custom((command, context) =>
            {
                var patchDoc = patchSelector.Compile()(command);

                TModel? model;
                try
                {
                    model = patchDoc.Patch.Deserialize(jsonTypeInfo);
                }
                catch (JsonException ex)
                {
                    context.AddFailure("Patch", $"Invalid patch JSON: {ex.Message}");
                    return;
                }

                if (model is null)
                {
                    context.AddFailure("Patch", "Could not deserialize patch into model.");
                    return;
                }

                var result = modelValidator.Validate(model);
                foreach (var failure in result.Errors)
                {
                    context.AddFailure(failure.PropertyName, failure.ErrorMessage);
                }
            });
    }
}