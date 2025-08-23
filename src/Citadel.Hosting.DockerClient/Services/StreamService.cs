using System.Buffers;
using System.Buffers.Binary;
using System.IO.Pipelines;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Hosting.DockerClient.Services;

public interface IStreamService
{
    IAsyncEnumerable<string> MonitorStreamForStringsAsync(Task<Stream> streamTask, CancellationToken cancellationToken = default);
    IAsyncEnumerable<ReadOnlyMemory<byte>> MonitorStreamForBytesAsync(Task<Stream> streamTask, CancellationToken cancellationToken = default);
    IAsyncEnumerable<T> MonitorStreamForMessagesAsync<T>(Task<Stream> streamTask, JsonTypeInfo<T> jsonTypeInfo, CancellationToken cancellationToken = default) where T : class;
}

internal class StreamService : IStreamService
{
    private const int HeaderLength = 8;
    private const int MaxPayloadLength = 2_000_000; // ~2MB

    public async IAsyncEnumerable<string> MonitorStreamForStringsAsync(Task<Stream> streamTask, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var byteMemory in MonitorStreamForBytesAsync(streamTask, cancellationToken).WithCancellation(cancellationToken))
        {
            yield return Encoding.UTF8.GetString(byteMemory.Span);
        }
    }

    public async IAsyncEnumerable<ReadOnlyMemory<byte>> MonitorStreamForBytesAsync(Task<Stream> streamTask, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var stream = await streamTask.ConfigureAwait(false);

        var bufferPool = MemoryPool<byte>.Shared;
        using var rentedPrimaryBuffer = bufferPool.Rent(8192);
        var primaryBuffer = rentedPrimaryBuffer.Memory;
        int bufferedBytesCount = 0;

        // Perform an initial read to determine if the stream is framed or not.
        bufferedBytesCount = await stream.ReadAsync(primaryBuffer, cancellationToken);
        if (bufferedBytesCount == 0)
        {
            yield break;
        }

        // Check if the stream is using the Docker log frame format.
        if (IsFramedLog(bufferedBytesCount, primaryBuffer))
        {
            // --- Framed Log Processing Logic ---
            int bufferOffset = 0;
            while (!cancellationToken.IsCancellationRequested)
            {
                // Ensure we have enough data for a header.
                if (bufferedBytesCount < HeaderLength)
                {
                    // If not, shift remaining bytes to the start and read more data.
                    if (bufferedBytesCount > 0 && bufferOffset > 0)
                    {
                        primaryBuffer.Slice(bufferOffset, bufferedBytesCount).CopyTo(primaryBuffer);
                    }
                    bufferOffset = 0;
                    int bytesRead = await stream.ReadAsync(primaryBuffer.Slice(bufferedBytesCount), cancellationToken);
                    if (bytesRead == 0) yield break; // End of stream
                    bufferedBytesCount += bytesRead;
                    continue;
                }

                var headerSpan = primaryBuffer.Span.Slice(bufferOffset, HeaderLength);
                int payloadLength = BinaryPrimitives.ReadInt32BigEndian(headerSpan.Slice(4, 4));

                if (payloadLength < 0 || payloadLength > MaxPayloadLength)
                {
                    throw new InvalidDataException("Invalid payload length detected.");
                }
                // Move offset past the header.
                bufferOffset += HeaderLength;
                bufferedBytesCount -= HeaderLength;

                if (payloadLength > 0)
                {
                    // The full payload might not be in the buffer yet. Read until it is.
                    while (bufferedBytesCount < payloadLength && !cancellationToken.IsCancellationRequested)
                    {
                        if (bufferOffset > 0)
                        {
                            primaryBuffer.Slice(bufferOffset, bufferedBytesCount).CopyTo(primaryBuffer);
                            bufferOffset = 0;
                        }

                        // Note: This assumes the payload fits in the primaryBuffer. For extremely large
                        // payloads, a more complex, chunked-reading approach would be needed.
                        // Given the buffer size and typical log sizes, this is a reasonable assumption.
                        int bytesRead = await stream.ReadAsync(primaryBuffer.Slice(bufferedBytesCount), cancellationToken);
                        if (bytesRead == 0) yield break; // Stream ended unexpectedly.
                        bufferedBytesCount += bytesRead;
                    }

                    if (bufferedBytesCount >= payloadLength)
                    {
                        var payload = primaryBuffer.Slice(bufferOffset, payloadLength);

                        int cleanedLength = StripAnsiInPlace(payload.Span);
                        var cleanedPayload = payload.Slice(0, cleanedLength);

                        int trimmedLength = TrimLineInPlace(cleanedPayload.Span);
                        var trimmedPayload = cleanedPayload.Slice(0, trimmedLength);

                        if (!trimmedPayload.IsEmpty)
                        {
                            yield return trimmedPayload;
                        }

                        bufferOffset += payloadLength;
                        bufferedBytesCount -= payloadLength;
                    }
                }
            }
        }
        else
        {
            // --- Unframed (Raw) Log Processing Logic ---
            int bufferOffset = 0;
            while (!cancellationToken.IsCancellationRequested)
            {
                var searchSpan = primaryBuffer.Span.Slice(bufferOffset, bufferedBytesCount);
                int newLineIndex = searchSpan.IndexOf((byte)'\n');

                if (newLineIndex != -1)
                {
                    var line = primaryBuffer.Slice(bufferOffset, newLineIndex);

                    int cleanedLength = StripAnsiInPlace(line.Span);
                    var cleanedLine = line.Slice(0, cleanedLength);

                    int trimmedLength = TrimLineInPlace(cleanedLine.Span);
                    var trimmedLine = cleanedLine.Slice(0, trimmedLength);

                    if (!trimmedLine.IsEmpty)
                    {
                        yield return trimmedLine;
                    }

                    bufferOffset += newLineIndex + 1;
                    bufferedBytesCount -= (newLineIndex + 1);
                    continue;
                }

                if (bufferOffset > 0)
                {
                    primaryBuffer.Slice(bufferOffset, bufferedBytesCount).CopyTo(primaryBuffer);
                    bufferOffset = 0;
                }

                if (bufferedBytesCount == primaryBuffer.Length)
                {
                    yield return primaryBuffer.Slice(0, bufferedBytesCount);
                    bufferedBytesCount = 0;
                    continue;
                }

                int bytesRead = await stream.ReadAsync(primaryBuffer.Slice(bufferedBytesCount), cancellationToken);
                if (bytesRead == 0)
                {
                    if (bufferedBytesCount > 0)
                    {
                        var finalLine = primaryBuffer.Slice(0, bufferedBytesCount);
                        int cleanedLength = StripAnsiInPlace(finalLine.Span);
                        var cleanedFinal = finalLine.Slice(0, cleanedLength);
                        int trimmedLength = TrimLineInPlace(cleanedFinal.Span);
                        var trimmedFinal = cleanedFinal.Slice(0, trimmedLength);
                        if (!trimmedFinal.IsEmpty)
                        {
                            yield return trimmedFinal;
                        }
                    }
                    break;
                }
                bufferedBytesCount += bytesRead;
            }
        }
    }

    public async IAsyncEnumerable<T> MonitorStreamForMessagesAsync<T>(Task<Stream> streamTask, JsonTypeInfo<T> jsonTypeInfo, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        where T : class
    {
        // TODO: handle error gracefully when task throws an exception
        using var stream = await streamTask.ConfigureAwait(false);
        var reader = PipeReader.Create(stream);
        while (true)
        {
            ReadResult result;
            try
            {
                result = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            var buffer = result.Buffer;

            while (TryParseJson(ref buffer, jsonTypeInfo, out T? item))
            {
                if (item != null)
                {
                    yield return item;
                }
            }

            reader.AdvanceTo(buffer.Start, buffer.End);

            if (result.IsCompleted)
            {
                break;
            }
        }

        await reader.CompleteAsync().ConfigureAwait(false);
    }

    private static bool TryParseJson<T>(ref ReadOnlySequence<byte> buffer, JsonTypeInfo<T> jsonTypeInfo, out T? result) where T : class
    {
        var reader = new Utf8JsonReader(buffer, isFinalBlock: false, state: default);

        // Storing the original buffer start is crucial for slicing later.
        var originalBufferStart = buffer.Start;

        try
        {
            // Attempt to deserialize. If the buffer is incomplete, JsonSerializer will return null
            // without throwing, which is the behavior we want.
            result = JsonSerializer.Deserialize(ref reader, jsonTypeInfo);

            if (result != null)
            {
                buffer = buffer.Slice(reader.BytesConsumed);
                return true;
            }
        }
        catch (JsonException)
        {
            // This indicates malformed JSON, not just an incomplete object.
            // We can't recover from this, so we should probably advance past the broken data.
            // A more robust implementation might try to find the next '{' to recover.
            // For now, we'll treat it as an unrecoverable error for this buffer segment.
            result = default;
            // To avoid an infinite loop on malformed JSON, we advance the buffer.
            buffer = buffer.Slice(buffer.End);
            return false;
        }

        // If we're here, it means we have an incomplete JSON object. We need more data.
        result = default;
        return false;
    }

    static bool IsFramedLog(int initialBytesRead, ReadOnlyMemory<byte> buffer) =>
        initialBytesRead >= HeaderLength &&
        buffer.Span[0] is >= 0 and <= 2 && // Stream type: stdin, stdout, stderr
        buffer.Span[1] == 0 &&
        buffer.Span[2] == 0 &&
        buffer.Span[3] == 0;

    static int StripAnsiInPlace(Span<byte> span)
    {
        int writeIndex = 0;
        for (int readIndex = 0; readIndex < span.Length; readIndex++)
        {
            if (span[readIndex] == 0x1B && readIndex + 1 < span.Length && span[readIndex + 1] == (byte)'[')
            {
                readIndex += 2;
                while (readIndex < span.Length && ((span[readIndex] >= (byte)'0' && span[readIndex] <= (byte)'9') || span[readIndex] == (byte)';'))
                {
                    readIndex++;
                }
                if (readIndex < span.Length && (span[readIndex] >= 0x40 && span[readIndex] <= 0x7E))
                {
                    continue;
                }
            }
            if (readIndex < span.Length)
            {
                span[writeIndex++] = span[readIndex];
            }
        }
        return writeIndex;
    }

    /// <summary>
    /// Trims leading and trailing CR and LF characters from a Span<byte> in-place.
    /// </summary>
    /// <returns>The new length of the span after trimming.</returns>
    static int TrimLineInPlace(Span<byte> span)
    {
        int start = 0;
        while (start < span.Length && (span[start] == (byte)'\r' || span[start] == (byte)'\n'))
        {
            start++;
        }

        int end = span.Length - 1;
        while (end >= start && (span[end] == (byte)'\r' || span[end] == (byte)'\n'))
        {
            end--;
        }

        int newLength = end - start + 1;
        if (newLength > 0 && start > 0)
        {
            span.Slice(start, newLength).CopyTo(span);
        }
        return newLength < 0 ? 0 : newLength;
    }
}
