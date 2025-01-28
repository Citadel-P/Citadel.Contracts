using LightResults;

namespace Hosting.Common.ErrorTypes;

public sealed class ClientRpcException(string message) : Error(message);
