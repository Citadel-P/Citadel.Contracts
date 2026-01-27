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
    public Task<Stream> OpenRawStreamAsync(CancellationToken ct = default)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return OpenPipeAsync(ct);

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux) || RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            return OpenUnixSocketAsync(ct);

        throw new NotSupportedException("The current operating system is not supported");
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

    private static async Task<Stream> OpenUnixSocketAsync(CancellationToken ct)
    {
        var udsEndPoint = new UnixDomainSocketEndPoint("/var/run/docker.sock");
        var provider = new UdsConnectionProvider(udsEndPoint);
        return await provider.ConnectAsync(default, ct).ConfigureAwait(false);
    }
}
