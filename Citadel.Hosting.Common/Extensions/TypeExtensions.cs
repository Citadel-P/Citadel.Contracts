namespace Hosting.Common.Extensions;

public static class TypeExtensions
{
    public static string? NullIfEmpty(this string? value) =>
    string.IsNullOrEmpty(value) ? null : value;

    public static List<T>? NullIfEmpty<T>(this List<T>? list) => list?.Count == 0 ? null : list;
}
