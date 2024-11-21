using LightResults;

namespace Hosting.Common.ErrorTypes;

public sealed class BadRequestError : Error
{
    public BadRequestError(string message) : base(ToDictionary(message))
    {
    }

    public BadRequestError(IDictionary<string, object> errors) : base(errors)
    {
    }

    private static Dictionary<string, object> ToDictionary(string message) => new()
    {
        { "", message }
    };
}