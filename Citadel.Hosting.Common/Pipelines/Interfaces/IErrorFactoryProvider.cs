using LightResults;

namespace Hosting.Common.Pipelines.Interfaces;

public interface IErrorFactoryProvider
{
    object CreateErrorResult(Type requestType, IError error);
}
