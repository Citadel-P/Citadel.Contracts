using Grpc.Core;
using LightResults;

namespace Hosting.Common.ErrorTypes;

public sealed class ClientRpcException(string message, StatusCode statusCode) : Error(message)
{
    public StatusCode StatusCode { get; } = statusCode;
}
