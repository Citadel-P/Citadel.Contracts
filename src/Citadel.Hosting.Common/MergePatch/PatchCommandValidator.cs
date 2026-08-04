using System.Linq.Expressions;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using FluentValidation;

namespace Hosting.Common.MergePatch;

public abstract class PatchCommandValidator<TCommand, TModel> : AbstractValidator<TCommand>
{
    protected PatchCommandValidator(Expression<Func<TCommand, JsonMergePatchDocument<TModel>>> patchSelector,
        JsonTypeInfo<TModel> jsonTypeInfo, IValidator<TModel> modelValidator)
    {
        var getPatch = patchSelector.Compile(preferInterpretation: true);

        RuleFor(patchSelector)
            .NotNull()
            .WithMessage("Patch cannot be null.");

        RuleFor(x => x)
            .Custom((command, context) =>
            {
                var patchDoc = getPatch(command);
                if (patchDoc is null)
                    return;

                JsonNode? patchNode;

                try
                {
                    patchNode = JsonNode.Parse(patchDoc.Patch.GetRawText());
                }
                catch (JsonException ex)
                {
                    context.AddFailure("Patch", $"Invalid patch JSON: {ex.Message}");
                    return;
                }

                if (patchNode is JsonObject { Count: 0 })
                    return;

                RemoveNullProperties(patchNode);

                TModel? model;
                try
                {
                    model = patchNode.Deserialize(jsonTypeInfo);
                }
                catch (JsonException ex)
                {
                    context.AddFailure("Patch", $"Invalid patch JSON: {ex.Message}");
                    return;
                }
                catch (NotSupportedException ex)
                {
                    context.AddFailure("Patch", $"Patch deserialization error: {ex.Message}");
                    return;
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
                {
                    context.AddFailure("Patch", $"Patch validation error: {ex.Message}");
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

    private static void RemoveNullProperties(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            foreach (var prop in obj.ToList())
            {
                if (prop.Value is JsonValue val && val.GetValue<object>() is null)
                {
                    obj.Remove(prop.Key);
                }
                else
                {
                    RemoveNullProperties(prop.Value);
                }
            }
        }
        else if (node is JsonArray array)
        {
            foreach (var item in array)
            {
                RemoveNullProperties(item);
            }
        }
    }
}
