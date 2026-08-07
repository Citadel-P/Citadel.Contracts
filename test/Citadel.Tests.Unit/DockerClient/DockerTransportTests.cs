using System.Net;
using System.Net.Sockets;
using Hosting.DockerClient.Services;

namespace Tests.Unit.DockerClient;

public sealed class DockerTransportTests
{
    [Fact]
    public async Task OpenRawStreamAsync_ShouldUseConfiguredTcpDockerHost()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var endpoint = (IPEndPoint)listener.LocalEndpoint;
            var acceptTask = listener.AcceptTcpClientAsync(cancellationToken).AsTask();

            await using var stream = await new DockerTransport(
                    $"tcp://127.0.0.1:{endpoint.Port}")
                .OpenRawStreamAsync(cancellationToken);
            using var accepted = await acceptTask;

            await stream.WriteAsync(new byte[] { 42 }, cancellationToken);
            var received = new byte[1];
            var count = await accepted.GetStream().ReadAsync(received, cancellationToken);

            Assert.Equal(1, count);
            Assert.Equal(42, received[0]);
        }
        finally
        {
            listener.Stop();
        }
    }
}
