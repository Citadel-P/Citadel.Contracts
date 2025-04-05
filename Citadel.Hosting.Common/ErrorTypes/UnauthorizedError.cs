using LightResults;

namespace Hosting.Common.ErrorTypes;

public sealed class UnauthorizedError(string message) : Error(message);
