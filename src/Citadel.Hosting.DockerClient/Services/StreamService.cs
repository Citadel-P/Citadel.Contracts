using System.Buffers;
using System.Buffers.Binary;
using System.IO.Pipelines;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Hosting.DockerClient.Services;

/// <summary>
/// Provides services for monitoring and parsing different types of streams from the Docker engine,
/// </summary>
public interface IStreamService
{
    /// <summary>
    /// Monitors a raw stream from Docker and yields processed byte arrays, typically representing log lines.
    /// It handles both framed (multiplexed) and unframed streams automatically.
    /// ANSI escape codes and whitespace are stripped from the output.
    /// </summary>
    IAsyncEnumerable<ReadOnlyMemory<byte>> MonitorStreamForBytesAsync(Task<Stream> streamTask, CancellationToken cancellationToken = default);

    /// <summary>
    /// A convenience wrapper around MonitorStreamForBytesAsync that decodes the resulting byte arrays into UTF-8 strings.
    /// </summary>
    IAsyncEnumerable<string> MonitorStreamForStringsAsync(Task<Stream> streamTask, CancellationToken cancellationToken = default);

    /// <summary>
    /// Monitors a stream of JSON objects, deserializing them into objects of type T.
    /// </summary>
    IAsyncEnumerable<T> MonitorStreamForMessagesAsync<T>(Task<Stream> streamTask, JsonTypeInfo<T> jsonTypeInfo, CancellationToken cancellationToken = default) where T : class;
}

internal class StreamService : IStreamService
{
    private const int HeaderLength = 8;

    public async IAsyncEnumerable<string> MonitorStreamForStringsAsync(Task<Stream> streamTask, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var bytes in MonitorStreamForBytesAsync(streamTask, ct).WithCancellation(ct))
        {
            yield return Encoding.UTF8.GetString(bytes.Span);
        }
    }

    public async IAsyncEnumerable<T> MonitorStreamForMessagesAsync<T>(Task<Stream> streamTask, JsonTypeInfo<T> jsonTypeInfo, [EnumeratorCancellation] CancellationToken ct) where T : class
    {
        using var stream = await streamTask.ConfigureAwait(false);
        var reader = PipeReader.Create(stream);

        try
        {
            while (true)
            {
                var result = await reader.ReadAsync(ct);
                var buffer = result.Buffer;

                // Process all complete JSON objects in the current buffer
                while (TryParseJsonObject(ref buffer, jsonTypeInfo, out T? item))
                {
                    if (item != null) yield return item;
                }

                if (result.IsCompleted)
                {
                    if (!IsAsciiWhitespace(buffer))
                        throw new InvalidDataException("Docker returned an incomplete JSON message.");

                    reader.AdvanceTo(buffer.End);
                    break;
                }

                // Advance to where we stopped parsing. 
                // We tell the pipe we 'examined' to the end so it waits for new data.
                reader.AdvanceTo(buffer.Start, buffer.End);
            }
        }
        finally { await reader.CompleteAsync(); }
    }

    private static bool TryParseJsonObject<T>(ref ReadOnlySequence<byte> buffer, JsonTypeInfo<T> jsonTypeInfo, out T? result) where T : class
    {
        if (buffer.IsEmpty) { result = null; return false; }

        var probe = new Utf8JsonReader(buffer, isFinalBlock: false, state: default);
        try
        {
            if (!probe.Read())
            {
                result = null;
                return false;
            }

            if (probe.TokenType != JsonTokenType.StartObject)
                throw new InvalidDataException("Docker returned a malformed JSON message.");

            if (!probe.TrySkip())
            {
                result = null;
                return false;
            }

            var objectEnd = probe.Position;
            var objectReader = new Utf8JsonReader(
                buffer.Slice(0, objectEnd),
                isFinalBlock: true,
                state: default);
            result = JsonSerializer.Deserialize(ref objectReader, jsonTypeInfo);
            buffer = buffer.Slice(objectEnd);
            return true;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Docker returned a malformed JSON message.", ex);
        }
    }
    
    public async IAsyncEnumerable<ReadOnlyMemory<byte>> MonitorStreamForBytesAsync(Task<Stream> streamTask, [EnumeratorCancellation] CancellationToken ct)
    {
        using var stream = await streamTask.ConfigureAwait(false);
        var reader = PipeReader.Create(stream);

        try
        {
            // Peek at the first 4 bytes to detect framing
            var result = await reader.ReadAtLeastAsync(4, ct);
            bool isFramed = IsFramedLog(result.Buffer);
            reader.AdvanceTo(result.Buffer.Start);

            var iterator = isFramed ? ProcessFramed(reader, ct) : ProcessRaw(reader, ct);
            await foreach (var item in iterator.WithCancellation(ct)) yield return item;
        }
        finally { await reader.CompleteAsync(); }
    }

    private static async IAsyncEnumerable<ReadOnlyMemory<byte>> ProcessFramed(PipeReader reader, [EnumeratorCancellation] CancellationToken ct)
    {
        while (true)
        {
            var result = await reader.ReadAtLeastAsync(HeaderLength, ct);
            if (result.Buffer.Length < HeaderLength) break;

            // Read payload length from 8-byte header
            int payloadLength = ReadBigEndianInt32(result.Buffer.Slice(4, 4));
            reader.AdvanceTo(result.Buffer.GetPosition(HeaderLength));

            if (payloadLength > 0)
            {
                result = await reader.ReadAtLeastAsync(payloadLength, ct);
                var payload = result.Buffer.Slice(0, payloadLength);

                yield return CleanAndCapture(payload);
                reader.AdvanceTo(payload.End);
            }
            if (result.IsCompleted) break;
        }
    }

    private static async IAsyncEnumerable<ReadOnlyMemory<byte>> ProcessRaw(PipeReader reader, [EnumeratorCancellation] CancellationToken ct)
    {
        while (true)
        {
            var result = await reader.ReadAsync(ct);
            var buffer = result.Buffer;

            while (TryReadLine(ref buffer, out var line))
            {
                yield return CleanAndCapture(line);
            }

            if (result.IsCompleted)
            {
                if (!buffer.IsEmpty)
                    yield return CleanAndCapture(buffer);

                reader.AdvanceTo(buffer.End);
                break;
            }

            reader.AdvanceTo(buffer.Start, buffer.End);
        }
    }

    private static int ReadBigEndianInt32(ReadOnlySequence<byte> sequence)
    {
        if (sequence.FirstSpan.Length >= 4) return BinaryPrimitives.ReadInt32BigEndian(sequence.FirstSpan);
        Span<byte> stack = stackalloc byte[4];
        sequence.CopyTo(stack);
        return BinaryPrimitives.ReadInt32BigEndian(stack);
    }

    private static bool TryReadLine(ref ReadOnlySequence<byte> buffer, out ReadOnlySequence<byte> line)
    {
        var pos = buffer.PositionOf((byte)'\n');
        if (pos == null) { line = default; return false; }
        line = buffer.Slice(0, pos.Value);
        buffer = buffer.Slice(buffer.GetPosition(1, pos.Value));
        return true;
    }

    private static ReadOnlyMemory<byte> CleanAndCapture(ReadOnlySequence<byte> sequence)
    {
        byte[] array = sequence.ToArray();
        var span = array.AsSpan();

        int start = 0;
        while (start < span.Length && IsAsciiWhitespace(span[start])) start++;

        int end = span.Length - 1;
        while (end >= start && IsAsciiWhitespace(span[end])) end--;

        int length = end - start + 1;

        if (length <= 0) return ReadOnlyMemory<byte>.Empty;

        return array.AsMemory(start, length);
    }

    private static bool IsFramedLog(ReadOnlySequence<byte> buffer)
    {
        if (buffer.Length < 4) return false;
        var s = buffer.FirstSpan;
        return s[0] <= 2 && s[1] == 0 && s[2] == 0 && s[3] == 0;
    }

    //private static int StripAnsiInPlace(Span<byte> span)
    //{
    //    int w = 0;
    //    for (int r = 0; r < span.Length; r++)
    //    {
    //        if (span[r] == 0x1B && r + 1 < span.Length && span[r + 1] == '[')
    //        {
    //            int t = r + 2;
    //            while (t < span.Length && ((span[t] >= '0' && span[t] <= '9') || span[t] == ';')) t++;
    //            if (t < span.Length && span[t] >= 0x40 && span[t] <= 0x7E) { r = t; continue; }
    //        }
    //        span[w++] = span[r];
    //    }
    //    return w;
    //}

    private static int TrimLineInPlace(Span<byte> span)
    {
        int s = 0;
        while (s < span.Length && IsAsciiWhitespace(span[s])) s++;
        int e = span.Length - 1;
        while (e >= s && IsAsciiWhitespace(span[e])) e--;
        int l = e - s + 1;
        if (l > 0 && s > 0) span.Slice(s, l).CopyTo(span);
        return Math.Max(0, l);
    }

    private static bool IsAsciiWhitespace(byte value)
        => value is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n'
            or (byte)'\f' or (byte)'\v';

    private static bool IsAsciiWhitespace(ReadOnlySequence<byte> sequence)
    {
        foreach (var segment in sequence)
        {
            foreach (var value in segment.Span)
            {
                if (!IsAsciiWhitespace(value))
                    return false;
            }
        }

        return true;
    }
}
