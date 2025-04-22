using System.Reflection;
using System.Runtime.Serialization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hosting.Common.Converters;

public class NullableEnumConverter<T> : JsonConverter<T?> where T : struct, Enum
{
    private static readonly Dictionary<string, T> _enumMemberToValueMap = [];
    private static readonly Dictionary<T, string> _valueToEnumMemberMap = [];

    static NullableEnumConverter()
    {
        // Restrict to public static fields to avoid accessing non-static fields
        foreach (var field in typeof(T).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            var attribute = (EnumMemberAttribute?)Attribute.GetCustomAttribute(field, typeof(EnumMemberAttribute));
            var enumValue = (T)field.GetValue(null)!;

            if (attribute?.Value != null)
            {
                _enumMemberToValueMap[attribute.Value] = enumValue;
                _valueToEnumMemberMap[enumValue] = attribute.Value;
            }
            else
            {
                _enumMemberToValueMap[field.Name] = enumValue;
                _valueToEnumMemberMap[enumValue] = field.Name;
            }
        }
    }

    public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
            return null;

        if (reader.TokenType == JsonTokenType.String)
        {
            var value = reader.GetString();
            if (string.IsNullOrEmpty(value))
                return null;

            if (_enumMemberToValueMap.TryGetValue(value, out var result))
                return result;
        }

        throw new JsonException($"Unable to convert \"{reader.GetString()}\" to {typeof(T)}.");
    }

    public override void Write(Utf8JsonWriter writer, T? value, JsonSerializerOptions options)
    {
        if (value.HasValue)
        {
            if (_valueToEnumMemberMap.TryGetValue(value.Value, out var enumMemberValue))
            {
                writer.WriteStringValue(enumMemberValue);
                return;
            }

            writer.WriteStringValue(value.Value.ToString());
        }
        else
        {
            writer.WriteNullValue();
        }
    }
}