namespace Hosting.Common.Exceptions;

/// <summary>
/// Used by the source generator to generate a safe enum converter (when deserialization fails).
/// </summary>
public class InvalidEnumValueException(string? message) : Exception(message) { }
