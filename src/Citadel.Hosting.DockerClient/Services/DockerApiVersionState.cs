namespace Hosting.DockerClient.Services;

internal sealed record DockerApiVersionInfo(
    string NegotiatedVersion,
    string DaemonMinimumVersion);

internal sealed class DockerApiVersionState : IDisposable
{
    private readonly SemaphoreSlim negotiationLock = new(1, 1);
    private readonly object identityLock = new();
    private DockerApiVersionInfo? current;
    private string? daemonId;

    public DockerApiVersionInfo? Current => Volatile.Read(ref current);

    public async ValueTask<DockerApiVersionInfo> GetOrCreateAsync(
        Func<CancellationToken, Task<DockerApiVersionInfo>> factory,
        CancellationToken cancellationToken)
    {
        var existing = Current;
        if (existing is not null)
            return existing;

        await negotiationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            existing = Current;
            if (existing is not null)
                return existing;

            var created = await factory(cancellationToken).ConfigureAwait(false);
            Volatile.Write(ref current, created);
            return created;
        }
        finally
        {
            negotiationLock.Release();
        }
    }

    public void ObserveDaemon(string? reportedDaemonId)
    {
        if (string.IsNullOrWhiteSpace(reportedDaemonId))
            return;

        var normalized = reportedDaemonId.Trim();
        lock (identityLock)
        {
            if (daemonId is null)
            {
                daemonId = normalized;
                return;
            }

            if (string.Equals(daemonId, normalized, StringComparison.Ordinal))
                return;

            daemonId = normalized;
            Volatile.Write(ref current, null);
        }
    }

    public void Invalidate() => Volatile.Write(ref current, null);

    public void Dispose() => negotiationLock.Dispose();
}
