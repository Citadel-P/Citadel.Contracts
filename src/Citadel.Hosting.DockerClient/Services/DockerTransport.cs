using System.IO.Pipes;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Hosting.DockerClient.Factories;

namespace Hosting.DockerClient.Services;

public interface IDockerTransport
{
    Task<Stream> OpenRawStreamAsync(CancellationToken ct = default);
}

internal sealed class DockerTransport : IDockerTransport
{
    private readonly string? dockerHost;

    public DockerTransport()
        : this(Environment.GetEnvironmentVariable("DOCKER_HOST"))
    {
    }

    internal DockerTransport(string? dockerHost)
    {
        this.dockerHost = string.IsNullOrWhiteSpace(dockerHost)
            ? null
            : dockerHost.Trim();
    }

    public Task<Stream> OpenRawStreamAsync(CancellationToken ct = default)
    {
        if (dockerHost is not null)
            return OpenConfiguredEndpointAsync(dockerHost, ct);

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return OpenPipeAsync(ct);

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux) || RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            return OpenUnixSocketAsync(ct);

        throw new NotSupportedException("The current operating system is not supported");
    }

    private static Task<Stream> OpenConfiguredEndpointAsync(
        string endpoint,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri))
            throw new InvalidOperationException($"DOCKER_HOST '{endpoint}' is not a valid absolute URI.");

        return uri.Scheme.ToLowerInvariant() switch
        {
            "tcp" or "http" => OpenTcpSocketAsync(uri, cancellationToken),
            "unix" => OpenUnixSocketAsync(uri.LocalPath, cancellationToken),
            "npipe" => OpenPipeAsync(cancellationToken),
            _ => throw new NotSupportedException(
                $"DOCKER_HOST scheme '{uri.Scheme}' is not supported. Use tcp, http, unix, or npipe.")
        };
    }

    private static async Task<Stream> OpenTcpSocketAsync(
        Uri endpoint,
        CancellationToken cancellationToken)
    {
        if (endpoint.Port <= 0)
            throw new InvalidOperationException("A TCP DOCKER_HOST endpoint must include a port.");

        var client = new TcpClient();
        try
        {
            await client.ConnectAsync(endpoint.Host, endpoint.Port, cancellationToken).ConfigureAwait(false);
            return client.GetStream();
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static async Task<Stream> OpenPipeAsync(CancellationToken ct)
    {
        var pipeStream = new NamedPipeClientStream(
            ".",
            "docker_engine",
            PipeDirection.InOut,
            PipeOptions.Asynchronous);

        await pipeStream.ConnectAsync(ct).ConfigureAwait(false);
        return pipeStream;
    }

    private static Task<Stream> OpenUnixSocketAsync(CancellationToken ct)
        => OpenUnixSocketAsync("/var/run/docker.sock", ct);

    private static async Task<Stream> OpenUnixSocketAsync(string path, CancellationToken ct)
    {
        var udsEndPoint = new UnixDomainSocketEndPoint(path);
        var provider = new UdsConnectionProvider(udsEndPoint);
        return await provider.ConnectAsync(default, ct).ConfigureAwait(false);
    }
}
