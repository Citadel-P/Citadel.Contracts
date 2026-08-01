using Hosting.DockerClient;
using Hosting.DockerClient.Services;
using Hosting.DockerClient.Models.Containers;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Refit;
using System.Net;

namespace Tests.Unit.DockerClient;

public sealed class ContainerCommandIdempotencyTests
{
    [Theory]
    [InlineData(ContainerAction.START)]
    [InlineData(ContainerAction.STOP)]
    public async Task PatchAsync_ShouldSucceed_WhenDockerReturnsNotModified(ContainerAction action)
    {
        var dockerClient = new Mock<IDockerClient>();
        var exception = await ApiException.Create(
            new HttpRequestMessage(HttpMethod.Post, "http://localhost/containers/container-id/action"),
            HttpMethod.Post,
            new HttpResponseMessage(HttpStatusCode.NotModified),
            new RefitSettings(),
            innerException: null);

        if (action == ContainerAction.START)
        {
            dockerClient
                .Setup(client => client.ContainerStart(
                    "container-id",
                    It.IsAny<string>(),
                    It.IsAny<CancellationToken>()))
                .ThrowsAsync(exception);
        }
        else
        {
            dockerClient
                .Setup(client => client.ContainerStop(
                    "container-id",
                    It.IsAny<string>(),
                    It.IsAny<int?>(),
                    It.IsAny<CancellationToken>()))
                .ThrowsAsync(exception);
        }

        var service = new ContainerService(
            dockerClient.Object,
            Mock.Of<IStreamService>(),
            Mock.Of<ICacheService>(),
            Mock.Of<IDockerConnection>(),
            NullLogger<ContainerService>.Instance);

        var result = await service.PatchAsync(
            new PatchContainersCommand(["container-id"], action),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess());
    }

    [Theory]
    [InlineData(ContainerAction.START)]
    [InlineData(ContainerAction.STOP)]
    public void NotModified_ShouldBeSuccess_WhenContainerAlreadyHasRequestedState(ContainerAction action)
    {
        Assert.True(ContainerService.IsAlreadyInDesiredState(action, HttpStatusCode.NotModified));
    }

    [Theory]
    [InlineData(ContainerAction.PAUSE)]
    [InlineData(ContainerAction.UNPAUSE)]
    [InlineData(ContainerAction.RESTART)]
    public void NotModified_ShouldNotHideUnexpectedResponses(ContainerAction action)
    {
        Assert.False(ContainerService.IsAlreadyInDesiredState(action, HttpStatusCode.NotModified));
    }

    [Fact]
    public void OtherFailures_ShouldNotBeTreatedAsIdempotentSuccess()
    {
        Assert.False(ContainerService.IsAlreadyInDesiredState(ContainerAction.START, HttpStatusCode.NotFound));
    }
}
