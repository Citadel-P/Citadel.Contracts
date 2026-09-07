using System.Text;

namespace Hosting.DockerClient.Services;

public interface IDockerConnection
{
    Task<Stream> OpenHijackedStreamAsync(HttpRequestMessage request, CancellationToken ct = default);
}

internal sealed class DockerConnection(IDockerTransport transport) : IDockerConnection
{
    public async Task<Stream> OpenHijackedStreamAsync(HttpRequestMessage request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var stream = await transport.OpenRawStreamAsync(ct).ConfigureAwait(false);
        try
        {
            await WriteRequestAsync(stream, request, ct).ConfigureAwait(false);

            // Keep bytes read beyond the response headers.
            var response = await ReadUpgradeResponseWithLeftoverAsync(stream, ct).ConfigureAwait(false);

            Stream result = response.Leftover is { Length: > 0 }
                ? new PrefixedStream(response.Stream, response.Leftover)
                : response.Stream;

            return response.IsChunked
                ? new ChunkedReadStream(result)
                : result;
        }
        catch
        {
            await stream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }


    private static async Task WriteRequestAsync(Stream stream, HttpRequestMessage request, CancellationToken ct)
    {
        if (request.Content is not null && request.Content.Headers.ContentLength is null)
        {
            throw new InvalidOperationException("Content-Length must be provided for hijacked requests.");
        }

        var path = request.RequestUri?.PathAndQuery ?? "/";
        var host = request.Headers.Host ?? request.RequestUri?.Host ?? "localhost";

        var sb = new StringBuilder();
        sb.Append(request.Method.Method).Append(' ').Append(path).Append(" HTTP/1.1\r\n");
        sb.Append("Host: ").Append(host).Append("\r\n");

        foreach (var header in request.Headers)
        {
            sb.Append(header.Key).Append(':').Append(' ').Append(string.Join(", ", header.Value)).Append("\r\n");
        }

        if (request.Content is not null)
        {
            foreach (var header in request.Content.Headers)
            {
                sb.Append(header.Key).Append(':').Append(' ').Append(string.Join(", ", header.Value)).Append("\r\n");
            }
        }

        sb.Append("\r\n");
        var headerBytes = Encoding.ASCII.GetBytes(sb.ToString());
        await stream.WriteAsync(headerBytes, ct).ConfigureAwait(false);

        if (request.Content is not null)
        {
            await request.Content.CopyToAsync(stream, ct).ConfigureAwait(false);
        }

        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    private static async Task<DockerResponseStream> ReadUpgradeResponseWithLeftoverAsync(Stream stream, CancellationToken ct)
    {
        byte[] buffer = new byte[1024];
        int totalRead = 0;

        while (true)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(totalRead, buffer.Length - totalRead), ct).ConfigureAwait(false);
            if (read == 0) throw new InvalidOperationException("Stream closed during handshake");
            totalRead += read;

            var span = buffer.AsSpan(0, totalRead);
            int index = span.IndexOf("\r\n\r\n"u8);
            if (index != -1)
            {
                int headerEnd = index + 4;

                var headerText = Encoding.ASCII.GetString(buffer, 0, index);
                var statusLineEnd = headerText.IndexOf("\r\n", StringComparison.Ordinal);
                var statusLine = statusLineEnd >= 0 ? headerText[..statusLineEnd] : headerText;
                if (!statusLine.Contains(" 101 ", StringComparison.Ordinal) &&
                    !statusLine.Contains(" 200 ", StringComparison.Ordinal))
                {
                    var body = await ReadErrorBodyAsync(stream, headerText,
                        buffer.AsMemory(headerEnd, totalRead - headerEnd), ct).ConfigureAwait(false);
                    throw new InvalidOperationException($"Docker request failed: {statusLine}. {body}");
                }

                var isChunked = headerText.Contains("Transfer-Encoding: chunked", StringComparison.OrdinalIgnoreCase);

                // Capture leftover
                int leftoverLength = totalRead - headerEnd;
                byte[]? leftover = null;
                if (leftoverLength > 0)
                {
                    leftover = new byte[leftoverLength];
                    Array.Copy(buffer, headerEnd, leftover, 0, leftoverLength);
                }

                return new DockerResponseStream(stream, leftover, isChunked);
            }

            if (totalRead == buffer.Length)
            {
                if (buffer.Length >= 16_384)
                    throw new InvalidOperationException("Docker response headers exceeded 16 KiB.");
                Array.Resize(ref buffer, buffer.Length * 2);
            }
        }
    }

    private static async Task<string> ReadErrorBodyAsync(Stream stream, string headers,
        ReadOnlyMemory<byte> prefix, CancellationToken ct)
    {
        // Error diagnostics are bounded and never wait for EOF on a keep-alive socket.
        var length = prefix.Length;
        foreach (var header in headers.Split("\r\n"))
            if (header.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(header.AsSpan("Content-Length:".Length).Trim(), out var declared)
                && declared >= 0)
                length = declared;
        length = Math.Min(length, 4096);
        var body = new byte[length];
        var copied = Math.Min(prefix.Length, length);
        prefix.Span[..copied].CopyTo(body);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        while (copied < length)
        {
            var read = await stream.ReadAsync(body.AsMemory(copied), timeout.Token).ConfigureAwait(false);
            if (read == 0) break;
            copied += read;
        }
        return Encoding.UTF8.GetString(body, 0, copied);
    }
}

internal sealed record DockerResponseStream(Stream Stream, byte[]? Leftover, bool IsChunked);

internal sealed class PrefixedStream : Stream
{
    private readonly Stream _innerStream;
    private ReadOnlyMemory<byte> _prefix;
    private bool _hasPrefix;

    public PrefixedStream(Stream innerStream, byte[] prefix)
    {
        _innerStream = innerStream ?? throw new ArgumentNullException(nameof(innerStream));
        _prefix = prefix ?? Array.Empty<byte>();
        _hasPrefix = _prefix.Length > 0;
    }

    public override bool CanRead => _innerStream.CanRead;
    public override bool CanSeek => false; // Network streams don't support seeking
    public override bool CanWrite => _innerStream.CanWrite;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (_hasPrefix)
        {
            int toCopy = Math.Min(_prefix.Length, buffer.Length);
            _prefix.Span[..toCopy].CopyTo(buffer.Span);

            _prefix = _prefix[toCopy..];
            if (_prefix.Length == 0)
            {
                _hasPrefix = false;
            }

            return toCopy;
        }

        return await _innerStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
    }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        // Writes always go directly to the inner stream
        await _innerStream.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
    }

    public override void Flush() => _innerStream.Flush();
    public override Task FlushAsync(CancellationToken cancellationToken) => _innerStream.FlushAsync(cancellationToken);

    // Standard Boilerplate for Sync methods
    public override int Read(byte[] buffer, int offset, int count)
    {
        if (_hasPrefix)
        {
            int toCopy = Math.Min((int)_prefix.Length, count);
            _prefix.Span[..toCopy].CopyTo(new Span<byte>(buffer, offset, count));
            _prefix = _prefix[toCopy..];
            if (_prefix.Length == 0) _hasPrefix = false;
            return toCopy;
        }
        return _innerStream.Read(buffer, offset, count);
    }

    public override void Write(byte[] buffer, int offset, int count)
        => _innerStream.Write(buffer, offset, count);

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _innerStream.Dispose();
        }
        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        await _innerStream.DisposeAsync().ConfigureAwait(false);
        await base.DisposeAsync().ConfigureAwait(false);
    }
}

internal sealed class ChunkedReadStream(Stream innerStream) : Stream
{
    private long chunkRemaining;
    private bool completed;

    public override bool CanRead => innerStream.CanRead;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (completed || buffer.Length == 0)
            return 0;

        var written = 0;
        while (written < buffer.Length && !completed)
        {
            if (chunkRemaining == 0)
            {
                var line = await ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (line is null)
                    break;

                var separator = line.IndexOf(';');
                var sizeText = separator >= 0 ? line[..separator] : line;
                if (!long.TryParse(sizeText.Trim(), System.Globalization.NumberStyles.HexNumber, null, out chunkRemaining))
                    throw new InvalidOperationException($"Invalid Docker chunk size: {line}");

                if (chunkRemaining == 0)
                {
                    await DrainTrailersAsync(cancellationToken).ConfigureAwait(false);
                    completed = true;
                    break;
                }
            }

            var toRead = (int)Math.Min(buffer.Length - written, chunkRemaining);
            var read = await innerStream.ReadAsync(buffer.Slice(written, toRead), cancellationToken).ConfigureAwait(false);
            if (read == 0)
                break;

            written += read;
            chunkRemaining -= read;

            if (chunkRemaining == 0)
                await ReadExpectedCrlfAsync(cancellationToken).ConfigureAwait(false);
        }

        return written;
    }

    private async Task<string?> ReadLineAsync(CancellationToken cancellationToken)
    {
        var bytes = new List<byte>(64);
        var buffer = new byte[1];

        while (true)
        {
            var read = await innerStream.ReadAsync(buffer.AsMemory(0, 1), cancellationToken).ConfigureAwait(false);
            if (read == 0)
                return bytes.Count == 0 ? null : Encoding.ASCII.GetString(bytes.ToArray());

            if (buffer[0] == (byte)'\n')
            {
                if (bytes.Count > 0 && bytes[^1] == (byte)'\r')
                    bytes.RemoveAt(bytes.Count - 1);
                return Encoding.ASCII.GetString(bytes.ToArray());
            }

            bytes.Add(buffer[0]);
            if (bytes.Count > 8192)
                throw new InvalidOperationException("Docker chunk header is too large.");
        }
    }

    private async Task ReadExpectedCrlfAsync(CancellationToken cancellationToken)
    {
        var buffer = new byte[2];
        var read = 0;
        while (read < buffer.Length)
        {
            var current = await innerStream.ReadAsync(buffer.AsMemory(read, buffer.Length - read), cancellationToken).ConfigureAwait(false);
            if (current == 0)
                throw new EndOfStreamException("Docker chunk ended before CRLF.");
            read += current;
        }

        if (buffer[0] != (byte)'\r' || buffer[1] != (byte)'\n')
            throw new InvalidOperationException("Docker chunk was not terminated with CRLF.");
    }

    private async Task DrainTrailersAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            var line = await ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null || line.Length == 0)
                return;
        }
    }

    public override int Read(byte[] buffer, int offset, int count)
        => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override void Flush() => throw new NotSupportedException();
    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            innerStream.Dispose();
        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        await innerStream.DisposeAsync().ConfigureAwait(false);
        await base.DisposeAsync().ConfigureAwait(false);
    }
}
