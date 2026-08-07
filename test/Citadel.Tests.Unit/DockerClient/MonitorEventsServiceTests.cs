using Hosting.DockerClient;
using Hosting.DockerClient.Models.Platforms;
using Hosting.DockerClient.Services;
using Moq;

namespace Tests.Unit.DockerClient;

public sealed class MonitorEventsServiceTests
{
    [Theory]
    [InlineData(EventMessageType.Service, "create")]
    [InlineData(EventMessageType.Node, "update")]
    [InlineData(EventMessageType.Secret, "remove")]
    [InlineData(EventMessageType.Config, "create")]
    [InlineData(EventMessageType.Builder, "prune")]
    public async Task SwarmAndBuilderEvents_ShouldBeForwardedWithoutInspectingTheResource(
        EventMessageType type,
        string action)
    {
        var service = CreateService();
        var message = new EventMessage
        {
            Type = type,
            Action = action,
            Scope = type == EventMessageType.Builder ? EventMessageScope.Local : EventMessageScope.Swarm,
            Actor = new EventActor { ID = "resource-1" }
        };

        var result = await service.GetEventAsync(message, TestContext.Current.CancellationToken);

        var resource = Assert.IsType<DaemonResourceResult>(result);
        Assert.Equal(type, resource.Type);
        Assert.Equal(action, resource.Action);
        Assert.Equal("resource-1", resource.ResourceId);
        Assert.Equal(message.Scope, resource.Scope);
    }

    [Fact]
    public async Task SwarmNetworkUpdate_ShouldBeForwardedAsAResourceEvent()
    {
        var service = CreateService();
        var message = new EventMessage
        {
            Type = EventMessageType.Network,
            Action = "update",
            Scope = EventMessageScope.Swarm,
            Actor = new EventActor { ID = "network-1" }
        };

        var result = await service.GetEventAsync(message, TestContext.Current.CancellationToken);

        var resource = Assert.IsType<DaemonResourceResult>(result);
        Assert.Equal(EventMessageType.Network, resource.Type);
        Assert.Equal(EventMessageScope.Swarm, resource.Scope);
    }

    [Fact]
    public async Task ContainerCreate_ShouldPreserveSwarmTaskClassificationFromEventAttributes()
    {
        var service = CreateService();
        var message = new EventMessage
        {
            Type = EventMessageType.Container,
            Action = "create",
            Scope = EventMessageScope.Local,
            Actor = new EventActor
            {
                ID = "container-1",
                Attributes = new Dictionary<string, string>
                {
                    ["com.docker.swarm.task.id"] = "task-1"
                }
            }
        };

        var result = await service.GetEventAsync(message, TestContext.Current.CancellationToken);

        var container = Assert.IsType<DaemonContainerResult>(result);
        Assert.True(container.Container.IsSwarmTask);
    }

    private static MonitorEventsService CreateService() => new(
        Mock.Of<IDockerClient>(),
        Mock.Of<ICacheService>(),
        Mock.Of<IImageService>(),
        Mock.Of<IVolumeService>(),
        Mock.Of<INetworkService>(),
        Mock.Of<IContainerService>(),
        Mock.Of<IStreamService>(),
        Mock.Of<Microsoft.Extensions.Logging.ILogger<MonitorEventsService>>());
}
