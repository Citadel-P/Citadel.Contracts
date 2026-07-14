namespace Hosting.DockerClient.Models.Containers;

public sealed record BinaryExecCommand(
    string ContainerId,
    IReadOnlyList<string> Command,
    IReadOnlyDictionary<string, string>? Environment = null,
    bool AttachStdout = true,
    bool AttachStderr = true,
    bool Tty = false);

public sealed record BinaryExecChunk(
    BinaryExecStream Stream,
    ReadOnlyMemory<byte> Data);

public enum BinaryExecStream
{
    Stdout,
    Stderr
}

public sealed class BinaryExecSession : IAsyncDisposable
{
    public required IAsyncEnumerable<BinaryExecChunk> Output { get; init; }

    public required Func<CancellationToken, Task<int?>> GetExitCodeAsync { get; init; }

    public required Func<ValueTask> CleanupAsync { get; init; }

    public ValueTask DisposeAsync()
        => CleanupAsync();
}
