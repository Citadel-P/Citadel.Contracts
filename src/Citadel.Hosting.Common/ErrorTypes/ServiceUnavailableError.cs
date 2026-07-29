using LightResults;

namespace Hosting.Common.ErrorTypes;

public sealed class ServiceUnavailableError(string message) : Error(message);
