using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace Hosting.DockerClient.Factories;
/// <summary>
/// Factory to generate the correct socket in order to connect to the Docker Api
/// </summary>
internal static class SocketFactory
{
    public static HttpMessageHandler CreateMessageHandler()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            return CreateSocketHandler();
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return CreatePipeHandler();
        }

        throw new NotSupportedException("The current operating system is not supported");
    }

    private static SocketsHttpHandler CreateSocketHandler()
    {
        UnixDomainSocketEndPoint udsEndPoint = new("/var/run/docker.sock");
        UdsConnectionProvider connection = new(udsEndPoint);

        return new SocketsHttpHandler
        {
            ConnectCallback = connection.ConnectAsync
        };
    }

    private static SocketsHttpHandler CreatePipeHandler() =>
        new ()
        {
            ConnectCallback = async (context, cancellationToken) =>
            {
                var pipeStream = new System.IO.Pipes.NamedPipeClientStream(
                    ".",
                    "docker_engine",
                    System.IO.Pipes.PipeDirection.InOut,
                    System.IO.Pipes.PipeOptions.Asynchronous);

                await pipeStream.ConnectAsync(cancellationToken).ConfigureAwait(false);
                return pipeStream;
            }
        };
}