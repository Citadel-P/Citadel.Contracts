using Hosting.Common.ErrorTypes;
using Hosting.DockerClient;
using Hosting.DockerClient.Compose.Parser;
using Hosting.DockerClient.Compose.Planner;
using Hosting.DockerClient.HttpClient;
using Hosting.DockerClient.Models.Containers;
using Hosting.DockerClient.Models.Images;
using Hosting.DockerClient.Models.Networks;
using Hosting.DockerClient.Services;
using LightResults;
using Moq;

namespace Tests.Unit.Compose;

public class DeploymentPlannerTests
{
    [Fact]
    public async Task DeployAsync_Should_PullImage_CreateAndStartContainer()
    {
        // Arrange
        var mockContainers = new Mock<IContainerService>();
        var mockImages = new Mock<IImageService>();
        var mockNetworks = new Mock<INetworkService>();
        var mockVolumes = new Mock<IVolumeService>();

        // Fake image inspect -> fail, so it triggers a pull
        mockImages.Setup(i => i.InspectAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure<ImageInspectResult>(new NotFoundError("not found")));

        // Fake image pull -> emit one message
        mockImages.Setup(i => i.StreamPullImage(It.IsAny<PullImageStreamCommand>(), It.IsAny<CancellationToken>()))
                  .Returns(FakeAsyncStream(new JSONMessage { Status = "Downloading", Progress = new JSONProgress() }));

        // Fake container create
        mockContainers.Setup(c => c.CreateAsync(It.IsAny<CreateContainersCommand>(), It.IsAny<CancellationToken>()))
                      .ReturnsAsync(Result.Success("container123"));

        var planner = new DeploymentPlanner(
            mockContainers.Object,
            mockImages.Object,
            mockNetworks.Object,
            mockVolumes.Object);

        var compose = new ComposeFile
        {
            Services = new Dictionary<string, Hosting.DockerClient.Compose.Parser.Service>
            {
                ["web"] = new Hosting.DockerClient.Compose.Parser.Service
                {
                    Image = "nginx:latest",
                    ContainerName = "web_1"
                }
            }
        };

        // Act
        var events = new List<DeploymentEvent>();
        await foreach (var ev in planner.DeployAsync(compose, new PullImageStreamCommand("", "", "", ""), TestContext.Current.CancellationToken))
            events.Add(ev);

        // Assert
        Assert.Contains(events, e => e is StepStartedEvent { StepId: "service:web:pull" });
        Assert.Contains(events, e => e is PullProgressEvent { Status: "Downloading" });
        Assert.Contains(events, e => e is StepCompletedEvent { StepId: "service:web:create" });
        Assert.Contains(events, e => e is StepCompletedEvent { StepId: "deploy:all" });

        mockImages.Verify(i => i.InspectAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        mockImages.Verify(i => i.StreamPullImage(It.IsAny<PullImageStreamCommand>(), It.IsAny<CancellationToken>()), Times.Once);
        mockContainers.Verify(c => c.CreateAsync(It.IsAny<CreateContainersCommand>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task DeployAsync_Should_SkipPull_WhenImageAlreadyExists()
    {
        // Arrange
        var mockContainers = new Mock<IContainerService>();
        var mockImages = new Mock<IImageService>();
        var mockNetworks = new Mock<INetworkService>();
        var mockVolumes = new Mock<IVolumeService>();

        // Fake image inspect -> success, no pull needed
        mockImages.Setup(i => i.InspectAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                  .ReturnsAsync(Result.Success(GetImageInspectResult()));

        mockContainers.Setup(c => c.CreateAsync(It.IsAny<CreateContainersCommand>(), It.IsAny<CancellationToken>()))
                      .ReturnsAsync(Result.Success("container123"));

        var planner = new DeploymentPlanner(
            mockContainers.Object, mockImages.Object, mockNetworks.Object, mockVolumes.Object);

        var compose = new ComposeFile
        {
            Services = new()
            {
                ["web"] = new Hosting.DockerClient.Compose.Parser.Service
                {
                    Image = "nginx:latest",
                    ContainerName = "web_1"
                }
            }
        };

        // Act
        var events = new List<DeploymentEvent>();
        await foreach (var ev in planner.DeployAsync(compose, new PullImageStreamCommand("", "", "", ""), CancellationToken.None))
            events.Add(ev);

        // Assert
        Assert.Contains(events, e => e is StepStartedEvent { StepId: "service:web:pull" });
        Assert.Contains(events, e => e is StepProgressEvent { StepId: "service:web:pull", Message: "Image already present - skipping pull" });
        Assert.Contains(events, e => e is StepCompletedEvent { StepId: "service:web:create" });
        Assert.Contains(events, e => e is StepCompletedEvent { StepId: "deploy:all" });
    }

    [Fact]
    public async Task DeployAsync_Should_EmitFailedEvent_WhenContainerCreationFails()
    {
        // Arrange
        var mockContainers = new Mock<IContainerService>();
        var mockImages = new Mock<IImageService>();
        var mockNetworks = new Mock<INetworkService>();
        var mockVolumes = new Mock<IVolumeService>();

        mockImages.Setup(i => i.InspectAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                  .ReturnsAsync(Result.Success(GetImageInspectResult()));

        mockContainers.Setup(c => c.CreateAsync(It.IsAny<CreateContainersCommand>(), It.IsAny<CancellationToken>()))
                      .ReturnsAsync(Result.Failure<string>(new Error("boom")));

        var planner = new DeploymentPlanner(
            mockContainers.Object, mockImages.Object, mockNetworks.Object, mockVolumes.Object);

        var compose = new ComposeFile
        {
            Services = new()
            {
                ["web"] = new Hosting.DockerClient.Compose.Parser.Service
                {
                    Image = "nginx:latest",
                    ContainerName = "web_1"
                }
            }
        };

        // Act
        var events = new List<DeploymentEvent>();
        await foreach (var ev in planner.DeployAsync(compose, new PullImageStreamCommand("", "", "", ""), CancellationToken.None))
            events.Add(ev);

        // Assert
        Assert.Contains(events, e => e is StepFailedEvent { StepId: "service:web:create" });
    }

    [Fact]
    public async Task DeployAsync_Should_SkipNetwork_WhenAlreadyExists()
    {
        // Arrange
        var mockContainers = new Mock<IContainerService>();
        var mockImages = new Mock<IImageService>();
        var mockNetworks = new Mock<INetworkService>();
        var mockVolumes = new Mock<IVolumeService>();
        var networkId = "netId1";
        var networkName = "net1";
        var networks = new List<NetworkResult>
        {
            new (networkId, networkName, false, "", "", false, false, false, false, false, false, null, null)
        };

        mockNetworks.Setup(n => n.ListAsync(It.IsAny<ListNetworksCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(networks);

        mockNetworks.Setup(n => n.InspectAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                    .ReturnsAsync(Result.Success(new InspectNetworkResult(networkId, networkName, "", "", false, false, false, "", false, false, false)));

        var planner = new DeploymentPlanner(
            mockContainers.Object, mockImages.Object, mockNetworks.Object, mockVolumes.Object);

        var compose = new ComposeFile { Networks = new() { [networkName] = new() } };

        // Act
        var events = new List<DeploymentEvent>();
        await foreach (var ev in planner.DeployAsync(compose, new PullImageStreamCommand("", "", "", ""), CancellationToken.None))
            events.Add(ev);

        // Assert
        Assert.DoesNotContain(events, e => e is StepFailedEvent);
        Assert.Contains(events, e => e is  StepProgressEvent { StepId: "network:net1:create", Message: "Network already exists - skipping" });
        Assert.Contains(events, e => e is StepCompletedEvent { StepId: "deploy:all" });
    }

    [Fact]
    public async Task DeployAsync_Should_RespectDependsOnOrder()
    {
        // Arrange
        var mockContainers = new Mock<IContainerService>();
        var mockImages = new Mock<IImageService>();
        var mockNetworks = new Mock<INetworkService>();
        var mockVolumes = new Mock<IVolumeService>();

        mockImages.Setup(i => i.InspectAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                  .ReturnsAsync(Result.Success(GetImageInspectResult()));

        mockContainers.Setup(c => c.CreateAsync(It.IsAny<CreateContainersCommand>(), It.IsAny<CancellationToken>()))
                      .ReturnsAsync(Result.Success("ok"));

        var planner = new DeploymentPlanner(mockContainers.Object, mockImages.Object, mockNetworks.Object, mockVolumes.Object);

        var compose = new ComposeFile
        {
            Services = new()
            {
                ["db"] = new Hosting.DockerClient.Compose.Parser.Service
                {
                    Image = "postgres",
                    ContainerName = "db_1"
                },
                ["web"] = new Hosting.DockerClient.Compose.Parser.Service
                {
                    Image = "nginx",
                    ContainerName = "web_1",
                    DependsOn = new Dictionary<string, DependsOnCondition>
                    {
                        ["db"] = new DependsOnCondition { Condition = "service_healthy" }
                    }
                }
            }
        };

        // Act
        var events = new List<DeploymentEvent>();
        await foreach (var ev in planner.DeployAsync(compose, new PullImageStreamCommand("", "", "", ""), CancellationToken.None))
            events.Add(ev);

        // Assert: db must be created before web
        var dbCreateIndex = events.FindIndex(e => e is StepCompletedEvent { StepId: "service:db:create" });
        var webCreateIndex = events.FindIndex(e => e is StepCompletedEvent { StepId: "service:web:create" });

        Assert.True(dbCreateIndex >= 0, "db should have been created");
        Assert.True(webCreateIndex >= 0, "web should have been created");
        Assert.True(dbCreateIndex < webCreateIndex, "db should be created before web");
    }

    private static async IAsyncEnumerable<T> FakeAsyncStream<T>(T item)
    {
        yield return item;
        await Task.CompletedTask;
    }

    private ImageInspectResult GetImageInspectResult() =>
        new
        (
            Id : "fake-id",
            Size: 12345678,
            Os: "linux",
            Created: "2025-01-01",
            Architecture: "amd64",
            Env: new List<string> { "VAR1=value1", "VAR2=value2" },
            Cmd: new List<string> { "/bin/sh", "-c", "nginx -g 'daemon off;'" },
            RepoTags: new List<string> { "nginx:latest" },
            Containers: new List<ContainerImage>(),
            Volumes: new List<string>(),
            ExposedPorts: new List<string> { "80/tcp", "443/tcp" },
            Layers: new List<HistoryResponseItem>(),
            Labels: new Dictionary<string, string>()
        );
}