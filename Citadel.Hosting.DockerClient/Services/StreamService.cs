using System.Buffers;
using System.Buffers.Binary;
using System.IO.Pipelines;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;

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
        using var stream = await streamTask;

        var bufferPool = MemoryPool<byte>.Shared;
        using var rentedPrimaryBuffer = bufferPool.Rent(8192); // Primary buffer for reading stream data
        var primaryBufferMemory = rentedPrimaryBuffer.Memory;
        
        char[] charBuffer = ArrayPool<char>.Shared.Rent(8192);
        var charBufferMemory = charBuffer.AsMemory();
        Decoder decoder = Encoding.UTF8.GetDecoder();

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                using var readTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                readTimeoutCts.CancelAfter(TimeSpan.FromSeconds(30));

                int initialBytesRead = 0;
                try
                {
                    // Read up to HeaderLength bytes into the beginning of our primary buffer memory
                    initialBytesRead = await stream.ReadAsync(primaryBufferMemory.Slice(0, HeaderLength), readTimeoutCts.Token);
                }
                catch (OperationCanceledException ex) when (ex.CancellationToken == readTimeoutCts?.Token)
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
                bool isFramedLog = false;
                if (initialBytesRead >= HeaderLength &&
                    primaryBufferMemory.Span[1] == 0 &&
                    primaryBufferMemory.Span[2] == 0 &&
                    primaryBufferMemory.Span[3] == 0)
                {
                    isFramedLog = true;
                }

                if (isFramedLog)
                {
                    // It's a framed log. Header is in primaryBufferMemory.Span.
                    // Access Span again for BinaryPrimitives.ReadInt32BigEndian
                    int payloadLength = BinaryPrimitives.ReadInt32BigEndian(primaryBufferMemory.Span.Slice(4, 4));

                    if (payloadLength < 0 || payloadLength > MaxPayloadLength)
                    {
                        var hex = BitConverter.ToString(primaryBufferMemory.Slice(0, HeaderLength).ToArray()); // Convert Memory to Array for BitConverter
                        throw new InvalidDataException($"Invalid payload length {payloadLength} from header bytes: {hex}. This indicates stream corruption.");
                    }

                    if (payloadLength == 0)
                    {
                        continue; // No payload for this frame, continue to next header
                    }

                    IMemoryOwner<byte>? tempRentedPayloadBuffer = null;
                    Memory<byte> currentPayloadMemory;

                    if (payloadLength > primaryBufferMemory.Length - HeaderLength)
                    {
                        tempRentedPayloadBuffer = bufferPool.Rent(payloadLength);
                        currentPayloadMemory = tempRentedPayloadBuffer.Memory[..payloadLength];
                    }
                    else
                    {
                        currentPayloadMemory = primaryBufferMemory.Slice(HeaderLength, payloadLength);
                    }

                    int bytesReadForPayload = 0;
                    while (bytesReadForPayload < payloadLength)
                    {
                        int readResult = await stream.ReadAsync(currentPayloadMemory.Slice(bytesReadForPayload), cancellationToken);

                        if (readResult == 0)
                        {
                            throw new IOException($"Docker log stream ended prematurely while reading payload (expected {payloadLength}, read {bytesReadForPayload}).");
                        }
                        bytesReadForPayload += readResult;
                    }

                    // Decode from currentPayloadMemory.Span to charBufferMemory.Span
                    int charsDecoded = decoder.GetChars(currentPayloadMemory.Span, charBufferMemory.Span, flush: false);
                    if (charsDecoded > 0)
                    {
                        var log = new string(charBuffer, 0, charsDecoded);
                        var processedLog = StripAnsiCodes(log).TrimEnd('\r', '\n');
                        if (!string.IsNullOrWhiteSpace(processedLog))
                        {
                            yield return processedLog;
                        }
                    }
                    tempRentedPayloadBuffer?.Dispose();
                }
                else // It's not a framed log; treat as raw text
                {
                    int currentReadLength = initialBytesRead;

                    while (currentReadLength < primaryBufferMemory.Length)
                    {
                        int readResult = await stream.ReadAsync(primaryBufferMemory.Slice(currentReadLength, 1), cancellationToken);
                        if (readResult == 0)
                        {
                            break; // Stream ended while reading a raw line.
                        }
                        currentReadLength += readResult;
                        if (primaryBufferMemory.Span[currentReadLength - 1] == '\n')
                        {
                            break; // End of line
                        }
                    }

                    // Decode the raw line from primaryBufferMemory.Span to charBufferMemory.Span
                    int charsDecoded = decoder.GetChars(primaryBufferMemory.Span.Slice(0, currentReadLength), charBufferMemory.Span, flush: false);
                    if (charsDecoded > 0)
                    {
                        var log = new string(charBuffer, 0, charsDecoded);
                        var processedLog = StripAnsiCodes(log).TrimEnd('\r', '\n');
                        if (!string.IsNullOrWhiteSpace(processedLog))
                        {
                            yield return processedLog;
                        }
                    }
                }
            }
        }
        finally
        {
            ArrayPool<char>.Shared.Return(charBuffer, clearArray: true);
        }
    }

    // Adapted from https://github.com/dotnet/runtime/issues/33030#issuecomment-1524227075
    public async IAsyncEnumerable<T> MonitorStreamForMessagesAsync<T>(Task<Stream> streamTask, JsonTypeInfo jsonTypeInfo, [EnumeratorCancellation] CancellationToken cancellationToken = default) where T : class
    {
        using var stream = await streamTask;
        var reader = PipeReader.Create(stream);
        
        while (true)
        {
            var result = await reader.ReadAsync(cancellationToken);
            var buffer = result.Buffer;
            SequencePosition? consumed = null;

            try
            {
                while (!buffer.IsEmpty && TryParseJson(ref buffer, out T item, jsonTypeInfo))
                {
                    if (item != null)
                        yield return item;

                    consumed = buffer.Start; // Mark the start of processed data
                }
            }
            finally
            {
                // Advance the reader to the last processed position
                reader.AdvanceTo(consumed ?? buffer.Start, buffer.End);
            }

            if (result.IsCompleted)
            {
                break;
            }
        }

        await reader.CompleteAsync().ConfigureAwait(false);
    }

    private static bool TryParseJson<T>(ref ReadOnlySequence<byte> buffer, out T result, JsonTypeInfo jsonTypeInfo) where T : class
    {
        var reader = new Utf8JsonReader(buffer, isFinalBlock: false, default);

        try
        {
            result = JsonSerializer.Deserialize(ref reader, jsonTypeInfo) as T;
            buffer = buffer.Slice(reader.BytesConsumed);
            return true;
        }
        catch
        {
            result = default;
            return false;
        }
    }

    private static string StripAnsiCodes(string input) =>
        Regex.Replace(input, @"\x1B\[[0-9;]*[mGKH]", "");
}
