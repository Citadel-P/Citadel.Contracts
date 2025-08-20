using LightResults;

namespace Hosting.Common.ErrorTypes;

public sealed class BadGatewayError : Error
{
    public BadGatewayError()
    { }

    public BadGatewayError(string message) : base(message)
    {
    }
}