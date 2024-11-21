using LightResults;

namespace Hosting.Common.ErrorTypes;

public sealed class NotFoundError(string message) : Error(message);