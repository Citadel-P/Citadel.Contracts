using LightResults;

namespace Hosting.Common.ErrorTypes;

public sealed class BadRequestError : Error
{
    public BadRequestError(string message) : base(message)
    {
    }

    public BadRequestError(string message, Dictionary<string, object> metadata) : base(message, metadata)
    {
    }
}