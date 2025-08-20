using System.Net;
using System.Net.Sockets;

namespace Hosting.DockerClient.Factories;

/// <summary>
/// Create a UDS (Unix Domain Sockets) connection
/// </summary>
internal sealed class UdsConnectionProvider(EndPoint endPoint)
{
    public async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext _, CancellationToken cancellationToken = default)
    {
        Socket socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);

        try
        {
            await socket.ConnectAsync(endPoint, cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}