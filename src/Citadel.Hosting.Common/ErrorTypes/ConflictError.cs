using LightResults;

namespace Hosting.Common.ErrorTypes;

public sealed class ConflictError : Error
{
    public ConflictError(string message) : base(message)
    {
    }

    public ConflictError(string message, Dictionary<string, object> metadata) : base(message, metadata)
    {
    }
}
