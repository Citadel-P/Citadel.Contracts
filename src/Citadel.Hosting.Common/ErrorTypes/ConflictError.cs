using LightResults;

namespace Hosting.Common.ErrorTypes;

public sealed class ConflictError(string message) : Error(message);