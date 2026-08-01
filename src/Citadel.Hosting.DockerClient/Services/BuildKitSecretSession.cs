using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Hosting.DockerClient.Models.Images;

namespace Hosting.DockerClient.Services;

internal sealed class BuildKitSecretSession : IAsyncDisposable
{
public const int MaxSecretBytes = 60 * 1024;
private const int MaxDataFrameBytes = 16 * 1024;
private const int MaxInboundDataBytes = 64 * 1024;
internal const int MaxConcurrentRequestStreams = 128;
public const string SecretServiceMethod = "/moby.buildkit.secrets.v1.Secrets/GetSecret";

    private static readonly byte[] ClientPreface = "PRI * HTTP/2.0\r\n\r\nSM\r\n\r\n"u8.ToArray();
    private readonly IDockerConnection dockerConnection;
    private readonly IReadOnlyDictionary<string, byte[]> secrets;
    private readonly CancellationTokenSource cts = new();
    private Task? serveTask;
    private Stream? stream;

    internal Task Completion => serveTask ?? Task.CompletedTask;

    public string Id { get; } = Guid.NewGuid().ToString("N");

    public BuildKitSecretSession(IDockerConnection dockerConnection, IReadOnlyList<BuildImageSecret> secrets)
    {
        ArgumentNullException.ThrowIfNull(dockerConnection);
        ArgumentNullException.ThrowIfNull(secrets);

        this.dockerConnection = dockerConnection;
        var secretMap = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var secret in secrets)
        {
            if (string.IsNullOrWhiteSpace(secret.Id))
                throw new ArgumentException("Build secret id is required.", nameof(secrets));

            if (secret.Value is null)
                throw new ArgumentException($"Build secret '{secret.Id}' has no value.", nameof(secrets));

            if (!secretMap.TryAdd(secret.Id, Encoding.UTF8.GetBytes(secret.Value)))
                throw new ArgumentException($"Build secret id '{secret.Id}' is mapped more than once.", nameof(secrets));
        }

        this.secrets = secretMap;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (secrets.Count == 0)
            return;

        var request = new HttpRequestMessage(HttpMethod.Post, new Uri("http://localhost/session"));
        request.Headers.TryAddWithoutValidation("Connection", "Upgrade");
        request.Headers.TryAddWithoutValidation("Upgrade", "h2c");
        request.Headers.TryAddWithoutValidation("X-Docker-Expose-Session-Uuid", Id);
        request.Headers.TryAddWithoutValidation("X-Docker-Expose-Session-Name", "citadel-build");
        request.Headers.TryAddWithoutValidation("X-Docker-Expose-Session-Sharedkey", CreateSharedKey());
        request.Headers.TryAddWithoutValidation("X-Docker-Expose-Session-Grpc-Method", SecretServiceMethod);

        stream = await dockerConnection.OpenHijackedStreamAsync(request, cancellationToken).ConfigureAwait(false);
        serveTask = Task.Run(() => ServeAsync(stream, cts.Token), CancellationToken.None);
    }

    public async ValueTask DisposeAsync()
    {
        await cts.CancelAsync().ConfigureAwait(false);
        if (stream is not null)
            await stream.DisposeAsync().ConfigureAwait(false);

        if (serveTask is not null)
        {
            try
            {
                await serveTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (IOException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }

        cts.Dispose();
    }

    private async Task ServeAsync(Stream sessionStream, CancellationToken cancellationToken)
    {
        var preface = new byte[ClientPreface.Length];
        await ReadExactlyAsync(sessionStream, preface, cancellationToken).ConfigureAwait(false);
        if (!preface.AsSpan().SequenceEqual(ClientPreface))
            throw new InvalidOperationException("Docker BuildKit session did not start with an HTTP/2 client preface.");

        await WriteFrameAsync(sessionStream, Http2FrameType.Settings, 0, 0, ReadOnlyMemory<byte>.Empty, cancellationToken).ConfigureAwait(false);

        var streams = new Dictionary<int, MemoryStream>();
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var frame = await ReadFrameAsync(sessionStream, cancellationToken).ConfigureAwait(false);
                if (frame is null)
                    return;

                switch (frame.Value.Type)
                {
                    case Http2FrameType.Settings when (frame.Value.Flags & 0x1) == 0:
                        await WriteFrameAsync(sessionStream, Http2FrameType.Settings, 0x1, 0, ReadOnlyMemory<byte>.Empty, cancellationToken).ConfigureAwait(false);
                        break;
                    case Http2FrameType.Ping:
                        await WriteFrameAsync(sessionStream, Http2FrameType.Ping, 0x1, 0, frame.Value.Payload, cancellationToken).ConfigureAwait(false);
                        break;
                    case Http2FrameType.Headers:
                        var headerBody = AddRequestStream(streams, frame.Value.StreamId);
                        if ((frame.Value.Flags & 0x1) != 0)
                        {
                            await WriteSecretResponseAsync(sessionStream, frame.Value.StreamId, string.Empty, cancellationToken).ConfigureAwait(false);
                            await headerBody.DisposeAsync().ConfigureAwait(false);
                            streams.Remove(frame.Value.StreamId);
                        }
                        break;
                    case Http2FrameType.Data:
                        if (!streams.TryGetValue(frame.Value.StreamId, out var body))
                            body = AddRequestStream(streams, frame.Value.StreamId);

                        var payload = RemovePadding(frame.Value.Payload, frame.Value.Flags);
                        if (body.Length + payload.Length > MaxInboundDataBytes)
                            throw new InvalidDataException("Docker BuildKit secret request exceeded the maximum supported size.");

                        await body.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
                        if ((frame.Value.Flags & 0x1) != 0)
                        {
                            var secretId = TryReadGrpcSecretId(body.ToArray());
                            await WriteSecretResponseAsync(sessionStream, frame.Value.StreamId, secretId, cancellationToken).ConfigureAwait(false);
                            await body.DisposeAsync().ConfigureAwait(false);
                            streams.Remove(frame.Value.StreamId);
                        }

                        break;
                    case Http2FrameType.GoAway:
                        return;
                }
            }
        }
        finally
        {
            foreach (var body in streams.Values)
                await body.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static MemoryStream AddRequestStream(Dictionary<int, MemoryStream> streams, int streamId)
    {
        if (streams.TryGetValue(streamId, out var existing))
            return existing;

        if (streams.Count >= MaxConcurrentRequestStreams)
            throw new InvalidDataException("Docker BuildKit secret session opened too many concurrent request streams.");

        var body = new MemoryStream();
        streams.Add(streamId, body);
        return body;
    }

    private async Task WriteSecretResponseAsync(Stream sessionStream, int streamId, string? secretId, CancellationToken cancellationToken)
    {
        await WriteResponseHeadersAsync(sessionStream, streamId, cancellationToken).ConfigureAwait(false);

        if (secretId is not null && secrets.TryGetValue(secretId, out var value))
        {
            if (value.Length > MaxSecretBytes)
            {
                await WriteTrailersAsync(sessionStream, streamId, "8", "secret too large", cancellationToken).ConfigureAwait(false);
                return;
            }

            var response = EncodeGetSecretResponse(value);
            await WriteDataFramesAsync(sessionStream, streamId, response, cancellationToken).ConfigureAwait(false);
            await WriteTrailersAsync(sessionStream, streamId, "0", null, cancellationToken).ConfigureAwait(false);
            return;
        }

        await WriteTrailersAsync(sessionStream, streamId, "5", "secret not found", cancellationToken).ConfigureAwait(false);
    }

    private static async Task WriteResponseHeadersAsync(Stream stream, int streamId, CancellationToken cancellationToken)
    {
        var headers = new HpackHeaderBlockBuilder();
        headers.AddStaticStatus200();
        headers.AddLiteral("content-type", "application/grpc");
        await WriteFrameAsync(stream, Http2FrameType.Headers, 0x4, streamId, headers.ToArray(), cancellationToken).ConfigureAwait(false);
    }

    private static async Task WriteTrailersAsync(Stream stream, int streamId, string grpcStatus, string? grpcMessage, CancellationToken cancellationToken)
    {
        var trailers = new HpackHeaderBlockBuilder();
        trailers.AddLiteral("grpc-status", grpcStatus);
        if (!string.IsNullOrWhiteSpace(grpcMessage))
            trailers.AddLiteral("grpc-message", Uri.EscapeDataString(grpcMessage));

        await WriteFrameAsync(stream, Http2FrameType.Headers, 0x5, streamId, trailers.ToArray(), cancellationToken).ConfigureAwait(false);
    }

    private static async Task WriteDataFramesAsync(
        Stream stream,
        int streamId,
        byte[] payload,
        CancellationToken cancellationToken)
    {
        var offset = 0;
        while (offset < payload.Length)
        {
            var length = Math.Min(MaxDataFrameBytes, payload.Length - offset);
            await WriteFrameAsync(
                stream,
                Http2FrameType.Data,
                0,
                streamId,
                payload.AsMemory(offset, length),
                cancellationToken).ConfigureAwait(false);
            offset += length;
        }
    }

    private static ReadOnlyMemory<byte> RemovePadding(byte[] payload, byte flags)
    {
        if ((flags & 0x8) == 0 || payload.Length == 0)
            return payload;

        var padLength = payload[0];
        if (padLength > payload.Length - 1)
            throw new InvalidDataException("Docker BuildKit session sent an invalid padded DATA frame.");

        var dataLength = Math.Max(0, payload.Length - 1 - padLength);
        return payload.AsMemory(1, dataLength);
    }

    private static string? TryReadGrpcSecretId(byte[] grpcBody)
    {
        try
        {
            if (grpcBody.Length < 5 || grpcBody[0] != 0)
                return null;

            var messageLength = BinaryPrimitives.ReadInt32BigEndian(grpcBody.AsSpan(1, 4));
            if (messageLength < 0 || grpcBody.Length - 5 < messageLength)
                return null;

            var message = grpcBody.AsSpan(5, messageLength);
            var offset = 0;
            while (offset < message.Length)
            {
                var key = ReadVarint(message, ref offset);
                var field = (int)(key >> 3);
                var wireType = (int)(key & 0x7);

                if (field == 1 && wireType == 2)
                {
                    var length = checked((int)ReadVarint(message, ref offset));
                    if (length < 0 || offset + length > message.Length)
                        return null;

                    return Encoding.UTF8.GetString(message.Slice(offset, length));
                }

                SkipProtoField(message, wireType, ref offset);
            }

            return null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or OverflowException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static byte[] EncodeGetSecretResponse(byte[] secret)
    {
        using var message = new MemoryStream();
        message.WriteByte(0x0A);
        WriteVarint(message, (ulong)secret.Length);
        message.Write(secret);

        var messageBytes = message.ToArray();
        var envelope = new byte[5 + messageBytes.Length];
        BinaryPrimitives.WriteInt32BigEndian(envelope.AsSpan(1, 4), messageBytes.Length);
        messageBytes.CopyTo(envelope.AsSpan(5));
        return envelope;
    }

    private static void SkipProtoField(ReadOnlySpan<byte> message, int wireType, ref int offset)
    {
        switch (wireType)
        {
            case 0:
                _ = ReadVarint(message, ref offset);
                break;
            case 1:
                offset += 8;
                break;
            case 2:
                var length = checked((int)ReadVarint(message, ref offset));
                offset += length;
                break;
            case 5:
                offset += 4;
                break;
            default:
                throw new InvalidOperationException($"Unsupported protobuf wire type {wireType}.");
        }

        if (offset > message.Length)
            throw new InvalidOperationException("Protobuf field exceeded the message length.");
    }

    private static ulong ReadVarint(ReadOnlySpan<byte> value, ref int offset)
    {
        ulong result = 0;
        var shift = 0;
        while (offset < value.Length && shift < 64)
        {
            var b = value[offset++];
            result |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0)
                return result;

            shift += 7;
        }

        throw new InvalidOperationException("Invalid protobuf varint.");
    }

    private static void WriteVarint(Stream stream, ulong value)
    {
        while (value >= 0x80)
        {
            stream.WriteByte((byte)(value | 0x80));
            value >>= 7;
        }

        stream.WriteByte((byte)value);
    }

    private static async Task<Http2Frame?> ReadFrameAsync(Stream stream, CancellationToken cancellationToken)
    {
        var header = new byte[9];
        var read = await ReadAtLeastOneAsync(stream, header, cancellationToken).ConfigureAwait(false);
        if (read == 0)
            return null;

        if (read < header.Length)
            await ReadExactlyAsync(stream, header.AsMemory(read), cancellationToken).ConfigureAwait(false);

        var length = (header[0] << 16) | (header[1] << 8) | header[2];
        var payload = new byte[length];
        if (length > 0)
            await ReadExactlyAsync(stream, payload, cancellationToken).ConfigureAwait(false);

        var streamId = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(5, 4)) & 0x7FFFFFFF;
        return new Http2Frame((Http2FrameType)header[3], header[4], streamId, payload);
    }

    private static async Task<int> ReadAtLeastOneAsync(Stream stream, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        var total = 0;
        while (total == 0)
        {
            var read = await stream.ReadAsync(buffer[total..], cancellationToken).ConfigureAwait(false);
            if (read == 0)
                return total;

            total += read;
        }

        return total;
    }

    private static async Task ReadExactlyAsync(Stream stream, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer[total..], cancellationToken).ConfigureAwait(false);
            if (read == 0)
                throw new EndOfStreamException("Unexpected end of Docker BuildKit session stream.");

            total += read;
        }
    }

    private static async Task WriteFrameAsync(
        Stream stream,
        Http2FrameType type,
        byte flags,
        int streamId,
        ReadOnlyMemory<byte> payload,
        CancellationToken cancellationToken)
    {
        if (payload.Length > 0xFFFFFF)
            throw new InvalidOperationException("HTTP/2 frame payload is too large.");

        var header = new byte[9];
        header[0] = (byte)(payload.Length >> 16);
        header[1] = (byte)(payload.Length >> 8);
        header[2] = (byte)payload.Length;
        header[3] = (byte)type;
        header[4] = flags;
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(5, 4), streamId & 0x7FFFFFFF);

        await stream.WriteAsync(header, cancellationToken).ConfigureAwait(false);
        if (payload.Length > 0)
            await stream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);

        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static string CreateSharedKey()
    {
        Span<byte> key = stackalloc byte[32];
        RandomNumberGenerator.Fill(key);
        return Convert.ToBase64String(key);
    }

    private readonly record struct Http2Frame(Http2FrameType Type, byte Flags, int StreamId, byte[] Payload);

    private enum Http2FrameType : byte
    {
        Data = 0x0,
        Headers = 0x1,
        Settings = 0x4,
        Ping = 0x6,
        GoAway = 0x7
    }

    private sealed class HpackHeaderBlockBuilder
    {
        private readonly MemoryStream stream = new();

        public void AddStaticStatus200() => stream.WriteByte(0x88);

        public void AddLiteral(string name, string value)
        {
            stream.WriteByte(0x00);
            WriteString(name);
            WriteString(value);
        }

        public byte[] ToArray() => stream.ToArray();

        private void WriteString(string value)
        {
            var bytes = Encoding.ASCII.GetBytes(value);
            WriteHpackLength(bytes.Length);
            stream.Write(bytes);
        }

        private void WriteHpackLength(int length)
        {
            if (length < 0x7F)
            {
                stream.WriteByte((byte)length);
                return;
            }

            stream.WriteByte(0x7F);
            var remaining = length - 0x7F;
            while (remaining >= 0x80)
            {
                stream.WriteByte((byte)(remaining % 0x80 + 0x80));
                remaining /= 0x80;
            }

            stream.WriteByte((byte)remaining);
        }
    }
}
