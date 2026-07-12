using LightResults;

namespace Hosting.Common.ErrorTypes;

public sealed class ForbiddenError : Error
{
    public ForbiddenError(string message) : base(message)
    {
    }

    public ForbiddenError(string message, Dictionary<string, object> metadata) : base(message, metadata)
    {
    }
}
