using LightResults;

namespace Hosting.Common.ErrorTypes;

public sealed class InternalServerError(string message) : Error(message);

