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
    IAsyncEnumerable<string> MonitorStreamForMessagesAsync(Task<Stream> streamTask, CancellationToken cancellationToken = default);

    IAsyncEnumerable<T> MonitorStreamForMessagesAsync<T>(Task<Stream> streamTask, JsonTypeInfo jsonTypeInfo, CancellationToken cancellationToken = default) where T : class;
}

internal class StreamService : IStreamService
{
    private const int HeaderLength = 8;
    private const int MaxPayloadLength = 2_000_000; // ~2MB

    public async IAsyncEnumerable<string> MonitorStreamForMessagesAsync(
        Task<Stream> streamTask,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var stream = await streamTask.ConfigureAwait(false);

        var bufferPool = MemoryPool<byte>.Shared;
        using var rentedPrimaryBuffer = bufferPool.Rent(8192);
        var primaryBufferMemory = rentedPrimaryBuffer.Memory;

        char[] charBuffer = ArrayPool<char>.Shared.Rent(8192);
        var charBufferMemory = charBuffer.AsMemory();
        Decoder decoder = Encoding.UTF8.GetDecoder();

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(30));

                int initialBytesRead;
                try
                {
                    // Read up to HeaderLength bytes into the beginning of our primary buffer memory
                    initialBytesRead = await stream.ReadAsync(primaryBufferMemory.Slice(0, HeaderLength), timeoutCts.Token);
                }
                catch (OperationCanceledException ex) when (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                {
                    Console.WriteLine("Docker log stream no data received within timeout for a new frame/line.");
                    yield break;
                }

                if (initialBytesRead == 0)
                {
                    Console.WriteLine("Docker log stream ended gracefully.");
                    yield break;
                }

                // Check if it's a valid Docker log header
                bool isFramedLog = initialBytesRead >= HeaderLength &&
                                   primaryBufferMemory.Span[1] == 0 &&
                                   primaryBufferMemory.Span[2] == 0 &&
                                   primaryBufferMemory.Span[3] == 0;

                if (isFramedLog)
                {
                    // It's a framed log. Header is in primaryBufferMemory.Span.
                    // Access Span again for BinaryPrimitives.ReadInt32BigEndian
                    int payloadLength = BinaryPrimitives.ReadInt32BigEndian(primaryBufferMemory.Span.Slice(4, 4));

                    if (payloadLength < 0 || payloadLength > MaxPayloadLength)
                        throw new InvalidDataException("Invalid payload length detected. Stream corrupted.");

                    if (payloadLength == 0) continue;

                    IMemoryOwner<byte>? tempRentedPayloadBuffer = null;
                    Memory<byte> currentPayloadMemory = payloadLength > primaryBufferMemory.Length - HeaderLength
                        ? (tempRentedPayloadBuffer = bufferPool.Rent(payloadLength)).Memory[..payloadLength]
                        : primaryBufferMemory.Slice(HeaderLength, payloadLength);

                    int bytesReadForPayload = 0;
                    while (bytesReadForPayload < payloadLength)
                    {
                        var read = await stream.ReadAsync(currentPayloadMemory.Slice(bytesReadForPayload), cancellationToken);
                        if (read == 0)
                            throw new IOException("Stream ended unexpectedly while reading payload.");

                        bytesReadForPayload += read;
                    }

                    int charsDecoded = decoder.GetChars(currentPayloadMemory.Span, charBufferMemory.Span, flush: false);
                    if (charsDecoded > 0)
                    {
                        var cleaned = StripAnsiInPlace(charBufferMemory.Span.Slice(0, charsDecoded));
                        var trimmed = TrimLineInPlace(cleaned);
                        if (!trimmed.IsEmpty)
                            yield return new string(trimmed);
                    }

                    tempRentedPayloadBuffer?.Dispose();
                }
                // It's not a framed log; treat as raw text
                else
                {
                    int currentReadLength = initialBytesRead;
                    while (currentReadLength < primaryBufferMemory.Length)
                    {
                        int read = await stream.ReadAsync(primaryBufferMemory.Slice(currentReadLength, 1), cancellationToken);
                        if (read == 0 || primaryBufferMemory.Span[currentReadLength] == '\n')
                            break;
                        currentReadLength += read;
                    }

                    // Decode the raw line from primaryBufferMemory.Span to charBufferMemory.Span
                    int charsDecoded = decoder.GetChars(primaryBufferMemory.Span.Slice(0, currentReadLength), charBufferMemory.Span, flush: false);
                    if (charsDecoded > 0)
                    {
                        var cleaned = StripAnsiInPlace(charBufferMemory.Span.Slice(0, charsDecoded));
                        var trimmed = TrimLineInPlace(cleaned);
                        if (!trimmed.IsEmpty)
                            yield return new string(trimmed);
                    }
                }
            }
        }
        finally
        {
            ArrayPool<char>.Shared.Return(charBuffer, clearArray: true);
        }
    }

    private static Span<char> TrimLineInPlace(Span<char> input)
    {
        int start = 0, end = input.Length - 1;

        while (start <= end && (input[start] == '\r' || input[start] == '\n')) start++;
        while (end >= start && (input[end] == '\r' || input[end] == '\n')) end--;

        return input.Slice(start, end - start + 1);
    }

    public async IAsyncEnumerable<T> MonitorStreamForMessagesAsync<T>(Task<Stream> streamTask, JsonTypeInfo jsonTypeInfo, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        where T : class
    {
        using var stream = await streamTask.ConfigureAwait(false);
        var reader = PipeReader.Create(stream);

        while (true)
        {
            var result = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            var buffer = result.Buffer;

            SequencePosition consumed = buffer.Start;
            SequencePosition examined = buffer.End;

            try
            {
                while (TryParseJson(ref buffer, out T item, jsonTypeInfo))
                {
                    if (item != null)
                        yield return item;

                    consumed = buffer.Start;
                }
            }
            finally
            {
                reader.AdvanceTo(consumed, examined);
            }

            if (result.IsCompleted)
                break;
        }

        await reader.CompleteAsync().ConfigureAwait(false);
    }

    private static bool TryParseJson<T>(ref ReadOnlySequence<byte> buffer, out T result, JsonTypeInfo jsonTypeInfo) where T : class
    {
        var reader = new Utf8JsonReader(buffer, isFinalBlock: false, state: default);

        try
        {
            result = JsonSerializer.Deserialize(ref reader, jsonTypeInfo) as T;
            buffer = buffer.Slice(reader.BytesConsumed);
            return result != null;
        }
        catch
        {
            result = default;
            return false;
        }
    }

    private static Span<char> StripAnsiInPlace(Span<char> span)
    {
        int write = 0;
        for (int read = 0; read < span.Length; read++)
        {
            if (span[read] == '\x1B' && read + 1 < span.Length && span[read + 1] == '[')
            {
                // Skip until a letter (m, G, K, or H)
                read += 2;
                while (read < span.Length && (char.IsDigit(span[read]) || span[read] == ';'))
                    read++;

                if (read < span.Length && (span[read] == 'm' || span[read] == 'G' || span[read] == 'K' || span[read] == 'H'))
                    continue; // skip the final ANSI character
            }

            if (read < span.Length)
            {
                span[write++] = span[read];
            }
        }
        return span[..write];
    }
}
