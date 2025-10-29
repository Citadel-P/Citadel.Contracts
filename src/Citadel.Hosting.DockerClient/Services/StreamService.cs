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
    private const int MaxPayloadLength = 2_000_000; // ~2MB safety limit

    /// <inheritdoc/>
    public async IAsyncEnumerable<string> MonitorStreamForStringsAsync(Task<Stream> streamTask, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var byteStream = MonitorStreamForBytesAsync(streamTask, cancellationToken);

        await foreach (var byteMemory in byteStream.WithCancellation(cancellationToken))
        {
            yield return Encoding.UTF8.GetString(byteMemory.Span);
        }
    }

    /// <inheritdoc/>
    public async IAsyncEnumerable<ReadOnlyMemory<byte>> MonitorStreamForBytesAsync(Task<Stream> streamTask, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var stream = await streamTask.ConfigureAwait(false);
        var byteStream = MonitorStreamForBytesCoreAsync(stream, cancellationToken);
        await foreach (var item in byteStream.WithCancellation(cancellationToken))
        {
            yield return item;
        }
    }

    /// <summary>
    /// The core implementation for processing raw byte streams. Assumes a valid, open stream.
    /// </summary>
    private async IAsyncEnumerable<ReadOnlyMemory<byte>> MonitorStreamForBytesCoreAsync(Stream stream, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var bufferPool = MemoryPool<byte>.Shared;
        using var rentedPrimaryBuffer = bufferPool.Rent(8192);
        var primaryBuffer = rentedPrimaryBuffer.Memory;
        int bufferedBytesCount = 0;

        bufferedBytesCount = await stream.ReadAsync(primaryBuffer, cancellationToken).ConfigureAwait(false);
        if (bufferedBytesCount == 0)
        {
            yield break;
        }

        // Ensure we have enough bytes to reliably detect framed logs
        if (bufferedBytesCount < HeaderLength)
        {
            while (bufferedBytesCount < HeaderLength)
            {
                var read = await stream.ReadAsync(primaryBuffer.Slice(bufferedBytesCount), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }
                bufferedBytesCount += read;
            }
        }

        if (IsFramedLog(bufferedBytesCount, primaryBuffer))
        {
            // --- Framed Log Processing Logic ---
            int bufferOffset = 0;
            while (!cancellationToken.IsCancellationRequested)
            {
                if (bufferedBytesCount < HeaderLength)
                {
                    if (bufferedBytesCount > 0 && bufferOffset > 0)
                    {
                        primaryBuffer.Slice(bufferOffset, bufferedBytesCount).CopyTo(primaryBuffer);
                    }
                    bufferOffset = 0;
                    int bytesRead = await stream.ReadAsync(primaryBuffer.Slice(bufferedBytesCount), cancellationToken).ConfigureAwait(false);
                    if (bytesRead == 0) yield break;
                    bufferedBytesCount += bytesRead;
                    continue;
                }

                var headerSpan = primaryBuffer.Span.Slice(bufferOffset, HeaderLength);
                int payloadLength = BinaryPrimitives.ReadInt32BigEndian(headerSpan.Slice(4, 4));

                if (payloadLength < 0 || payloadLength > MaxPayloadLength)
                {
                    throw new InvalidDataException("Invalid payload length detected.");
                }

                bufferOffset += HeaderLength;
                bufferedBytesCount -= HeaderLength;

                if (payloadLength > 0)
                {
                    if (payloadLength > primaryBuffer.Length)
                    {
                        using var rentedLarge = MemoryPool<byte>.Shared.Rent(payloadLength);
                        var largeBuffer = rentedLarge.Memory.Slice(0, payloadLength);

                        int copied = Math.Min(bufferedBytesCount, payloadLength);
                        if (copied > 0)
                        {
                            primaryBuffer.Slice(bufferOffset, copied).CopyTo(largeBuffer);
                            bufferOffset += copied;
                            bufferedBytesCount -= copied;
                        }

                        int remaining = payloadLength - copied;
                        int totalRead = 0;
                        while (remaining > 0 && !cancellationToken.IsCancellationRequested)
                        {
                            int read = await stream.ReadAsync(largeBuffer.Slice(copied + totalRead, remaining), cancellationToken).ConfigureAwait(false);
                            if (read == 0) yield break;
                            totalRead += read;
                            remaining -= read;
                        }

                        int cleanedLength = StripAnsiInPlace(largeBuffer.Span);
                        int trimmedLength = TrimLineInPlace(largeBuffer.Span.Slice(0, cleanedLength));
                        if (trimmedLength > 0)
                        {
                            var output = new byte[trimmedLength];
                            largeBuffer.Slice(0, trimmedLength).CopyTo(output);
                            yield return output;
                        }
                    }
                    else
                    {
                        while (bufferedBytesCount < payloadLength && !cancellationToken.IsCancellationRequested)
                        {
                            if (bufferOffset > 0)
                            {
                                primaryBuffer.Slice(bufferOffset, bufferedBytesCount).CopyTo(primaryBuffer);
                                bufferOffset = 0;
                            }
                            int bytesRead = await stream.ReadAsync(primaryBuffer.Slice(bufferedBytesCount), cancellationToken).ConfigureAwait(false);
                            if (bytesRead == 0) yield break;
                            bufferedBytesCount += bytesRead;
                        }

                        if (bufferedBytesCount >= payloadLength)
                        {
                            var payload = primaryBuffer.Slice(bufferOffset, payloadLength);
                            int cleanedLength = StripAnsiInPlace(payload.Span);
                            int trimmedLength = TrimLineInPlace(payload.Span.Slice(0, cleanedLength));
                            if (trimmedLength > 0)
                            {
                                yield return payload.Slice(0, trimmedLength);
                            }
                            bufferOffset += payloadLength;
                            bufferedBytesCount -= payloadLength;
                        }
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
                    int trimmedLength = TrimLineInPlace(line.Span.Slice(0, cleanedLength));
                    if (trimmedLength > 0)
                    {
                        yield return line.Slice(0, trimmedLength);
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
                    var chunk = primaryBuffer.Slice(0, bufferedBytesCount);
                    int cleanedLength = StripAnsiInPlace(chunk.Span);
                    if (cleanedLength > 0)
                    {
                        yield return chunk.Slice(0, cleanedLength);
                    }
                    bufferedBytesCount = 0;
                    continue;
                }

                int bytesRead = await stream.ReadAsync(primaryBuffer.Slice(bufferedBytesCount), cancellationToken).ConfigureAwait(false);
                if (bytesRead == 0)
                {
                    if (bufferedBytesCount > 0)
                    {
                        var finalLine = primaryBuffer.Slice(0, bufferedBytesCount);
                        int cleanedLength = StripAnsiInPlace(finalLine.Span);
                        int trimmedLength = TrimLineInPlace(finalLine.Span.Slice(0, cleanedLength));
                        if (trimmedLength > 0)
                        {
                            yield return finalLine.Slice(0, trimmedLength);
                        }
                    }
                    break;
                }
                bufferedBytesCount += bytesRead;
            }
        }
    }

    /// <inheritdoc/>
    public async IAsyncEnumerable<T> MonitorStreamForMessagesAsync<T>(Task<Stream> streamTask, JsonTypeInfo<T> jsonTypeInfo, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        where T : class
    {
        // This public wrapper handles the setup phase. If streamTask fails, the exception
        // is thrown here, before any iteration begins, and can be caught by the consumer.
        using var stream = await streamTask.ConfigureAwait(false);

        // Once the stream is acquired, we delegate to the core iterator method.
        var messages = MonitorStreamForMessagesCoreAsync(stream, jsonTypeInfo, cancellationToken);

        await foreach (var message in messages.WithCancellation(cancellationToken))
        {
            yield return message;
        }
    }

    /// <summary>
    /// The core iterator for JSON message streams. It assumes a valid, open stream.
    /// </summary>
    private async IAsyncEnumerable<T> MonitorStreamForMessagesCoreAsync<T>(
        Stream stream,
        JsonTypeInfo<T> jsonTypeInfo,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
        where T : class
    {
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

    #region Helper Methods

    private static bool TryParseJson<T>(ref ReadOnlySequence<byte> buffer, JsonTypeInfo<T> jsonTypeInfo, out T? result) where T : class
    {
        var reader = new Utf8JsonReader(buffer, isFinalBlock: false, state: default);
        try
        {
            if (JsonSerializer.Deserialize(ref reader, jsonTypeInfo) is T item)
            {
                result = item;
                buffer = buffer.Slice(reader.BytesConsumed);
                return true;
            }
        }
        catch (JsonException)
        {
            // Malformed JSON detected. To prevent an infinite loop, we advance the buffer past the invalid data.
            // A more advanced implementation might try to find the next valid JSON start token '{'.
            result = default;
            buffer = buffer.Slice(buffer.End);
            return false;
        }
        // Incomplete JSON object, need more data.
        result = default;
        return false;
    }

    private static bool IsFramedLog(int initialBytesRead, ReadOnlyMemory<byte> buffer) =>
        initialBytesRead >= HeaderLength &&
        buffer.Span[0] is >= 0 and <= 2 && // Stream type: stdin, stdout, stderr
        buffer.Span[1] == 0 &&
        buffer.Span[2] == 0 &&
        buffer.Span[3] == 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int StripAnsiInPlace(Span<byte> span)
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

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int TrimLineInPlace(Span<byte> span)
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

    #endregion
}
