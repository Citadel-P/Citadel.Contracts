using LightResults;

namespace Hosting.Common.ErrorTypes;

public sealed class ForbiddenError(string message) : Error(message);
