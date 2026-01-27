using System.Buffers;
using System.Runtime.CompilerServices;

namespace Hosting.DockerClient.Services;

public interface IExecSession : IAsyncDisposable
{
    IAsyncEnumerable<ReadOnlyMemory<byte>> Output { get; }
    Task SendAsync(ReadOnlyMemory<byte> input, CancellationToken ct);
    Task ResizeAsync(int cols, int rows, CancellationToken ct);
}

internal sealed class ExecSession : IExecSession
{
    private readonly Stream _stream;
    private readonly Func<int, int, CancellationToken, Task> _execResize;

    public ExecSession(Stream stream, Func<int, int, CancellationToken, Task> execResize)
    {
        _stream = stream ?? throw new ArgumentNullException(nameof(stream));
        _execResize = execResize ?? throw new ArgumentNullException(nameof(execResize));

        if (!_stream.CanRead || !_stream.CanWrite)
            throw new NotSupportedException("Exec session requires a stream that supports both reading and writing.");
    }

    public IAsyncEnumerable<ReadOnlyMemory<byte>> Output => ReadOutputAsync();

    private async IAsyncEnumerable<ReadOnlyMemory<byte>> ReadOutputAsync([EnumeratorCancellation] CancellationToken ct = default)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(4096);

        try
        {
            while (true)
            {
                int read;
                try
                {
                    read = await _stream.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    yield break;
                }

                if (read == 0)
                    yield break;

                yield return buffer.AsMemory(0, read).ToArray();
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public async Task SendAsync(ReadOnlyMemory<byte> input, CancellationToken ct)
    {
        await _stream.WriteAsync(input, ct).ConfigureAwait(false);
        await _stream.FlushAsync(ct).ConfigureAwait(false);
    }

    public Task ResizeAsync(int cols, int rows, CancellationToken ct) => _execResize(cols, rows, ct);

    public ValueTask DisposeAsync() => _stream.DisposeAsync();
}
