using System.Text.Json.Serialization;
using System.Text.Json;

namespace Hosting.Common.Converters;

public sealed class DatetimeOffsetConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var dateString = reader.GetString() ?? throw new JsonException("Expected date string but got null.");
        return DateTimeOffset.Parse(dateString);
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ssZ"));
    }
}