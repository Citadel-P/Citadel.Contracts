using Hosting.DockerClient.Services;

namespace Hosting.DockerClient.Factories;

internal static class SocketFactory
{
    public static HttpMessageHandler CreateMessageHandler() 
        => new SocketsHttpHandler
        {
            ConnectCallback = async (context, cancellationToken) => await new DockerTransport().OpenRawStreamAsync(cancellationToken)
        };
}