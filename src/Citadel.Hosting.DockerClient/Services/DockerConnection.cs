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
        await WriteRequestAsync(stream, request, ct).ConfigureAwait(false);

        // Get the stream and any bytes read past the \r\n\r\n
        var (rawStream, leftover) = await ReadUpgradeResponseWithLeftoverAsync(stream, ct).ConfigureAwait(false);

        // Wrap if necessary
        return leftover is { Length: > 0 }
            ? new PrefixedStream(rawStream, leftover)
            : rawStream;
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

    private static async Task<(Stream Stream, byte[]? Leftover)> ReadUpgradeResponseWithLeftoverAsync(Stream stream, CancellationToken ct)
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

                // Validate Status
                var headerText = Encoding.ASCII.GetString(buffer, 0, index);
                if (!headerText.Contains("101") && !headerText.Contains("200"))
                    throw new InvalidOperationException($"Docker upgrade failed: {headerText}");

                // Capture leftover
                int leftoverLength = totalRead - headerEnd;
                byte[]? leftover = null;
                if (leftoverLength > 0)
                {
                    leftover = new byte[leftoverLength];
                    Array.Copy(buffer, headerEnd, leftover, 0, leftoverLength);
                }

                return (stream, leftover);
            }

            if (totalRead == buffer.Length) Array.Resize(ref buffer, buffer.Length * 2);
        }
    }
}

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
