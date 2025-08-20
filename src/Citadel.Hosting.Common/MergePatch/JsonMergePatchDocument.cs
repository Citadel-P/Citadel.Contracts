using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Hosting.Common.MergePatch;

public class JsonMergePatchDocument<T>
{
    public JsonElement Patch { get; set; }

    public string ApplyTo(object original, JsonTypeInfo<T> jsonTypeInfo)
    {
        var originalJson = JsonSerializer.Serialize(original, jsonTypeInfo);
        return MergePatch.Apply(originalJson, Patch);
    }

    public T ApplyTo(T original, JsonTypeInfo<T> jsonTypeInfo)
    {
        var originalJson = JsonSerializer.Serialize(original, jsonTypeInfo);
        return JsonSerializer.Deserialize(MergePatch.Apply(originalJson, Patch), jsonTypeInfo)!;
    }

    public static JsonMergePatchDocument<T> FromJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return new JsonMergePatchDocument<T>
        {
            Patch = doc.RootElement.Clone()
        };
    }
}
public static class MergePatch
{
    public static string Apply(string originalJson, JsonElement patch)
    {
        using var target = JsonDocument.Parse(originalJson);
        var buffer = new ArrayBufferWriter<byte>();
        using var writer = new Utf8JsonWriter(buffer);

        ApplyPatch(target.RootElement, patch, writer);
        writer.Flush();

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static void ApplyPatch(JsonElement target, JsonElement patch, Utf8JsonWriter writer)
    {
        if (patch.ValueKind != JsonValueKind.Object || target.ValueKind != JsonValueKind.Object)
        {
            patch.WriteTo(writer);
            return;
        }

        writer.WriteStartObject();

        var patchProps = patch.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.OrdinalIgnoreCase);

        foreach (var prop in target.EnumerateObject())
        {
            if (!patchProps.TryGetValue(prop.Name, out var patchVal))
            {
                writer.WritePropertyName(prop.Name);
                prop.Value.WriteTo(writer);
                continue;
            }

            if (patchVal.ValueKind == JsonValueKind.Null)
                continue;

            writer.WritePropertyName(prop.Name);
            if (prop.Value.ValueKind == JsonValueKind.Object && patchVal.ValueKind == JsonValueKind.Object)
                ApplyPatch(prop.Value, patchVal, writer); // recursive
            else
                patchVal.WriteTo(writer);

            patchProps.Remove(prop.Name);
        }

        foreach (var kv in patchProps)
        {
            if (kv.Value.ValueKind != JsonValueKind.Null)
            {
                writer.WritePropertyName(kv.Key);
                kv.Value.WriteTo(writer);
            }
        }

        writer.WriteEndObject();
    }
}

public static class JsonMergePatchMapper
{
    public static JsonMergePatchDocument<TTarget> Map<TSource, TTarget>(this JsonMergePatchDocument<TSource> source)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            source.Patch.WriteTo(writer);
        }

        using var parsed = JsonDocument.Parse(buffer.WrittenMemory);
        return new JsonMergePatchDocument<TTarget>
        {
            Patch = parsed.RootElement.Clone()
        };
    }
}