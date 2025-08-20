using FluentValidation;

namespace Hosting.Common.Pipelines.Interfaces;

public interface IValidatorMetadataProvider
{
    IValidator? ResolveValidator(object request);
}