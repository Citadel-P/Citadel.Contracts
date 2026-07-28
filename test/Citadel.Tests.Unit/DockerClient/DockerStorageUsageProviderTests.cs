using Hosting.DockerClient;
using Hosting.DockerClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Tests.Unit.DockerClient;

public sealed class DockerStorageUsageProviderTests
{
    [Fact]
    public async Task GetAsync_ShouldAggregateAndCacheDockerStorageUsage()
    {
        var dockerClient = new Mock<IDockerClient>();
        dockerClient
            .Setup(client => client.SystemDataUsage(
                It.IsAny<IEnumerable<Anonymous>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SystemDataUsageResponse
            {
                LayersSize = 20,
                Volumes =
                [
                    new Volume { UsageData = new UsageData { Size = 5 } },
                    new Volume { UsageData = new UsageData { Size = 7 } }
                ]
            });

        var timeProvider = new TestTimeProvider(DateTimeOffset.Parse("2026-01-01T00:00:00Z"));
        var provider = new DockerStorageUsageProvider(
            dockerClient.Object,
            NullLogger<DockerStorageUsageProvider>.Instance,
            timeProvider);

        var first = await provider.GetAsync(TestContext.Current.CancellationToken);
        timeProvider.Advance(DockerStorageUsageProvider.RefreshInterval - TimeSpan.FromSeconds(1));
        var cached = await provider.GetAsync(TestContext.Current.CancellationToken);

        Assert.Equal(new DockerStorageUsage(20, 12), first);
        Assert.Same(first, cached);
        dockerClient.Verify(
            client => client.SystemDataUsage(
                It.IsAny<IEnumerable<Anonymous>>(),
                It.IsAny<CancellationToken>()),
            Times.Once);

        timeProvider.Advance(TimeSpan.FromSeconds(2));
        await provider.GetAsync(TestContext.Current.CancellationToken);

        dockerClient.Verify(
            client => client.SystemDataUsage(
                It.IsAny<IEnumerable<Anonymous>>(),
                It.IsAny<CancellationToken>()),
            Times.Exactly(2));
    }

    [Fact]
    public void Map_ShouldNotReportPartialVolumeUsage()
    {
        var result = DockerStorageUsageProvider.Map(new SystemDataUsageResponse
        {
            LayersSize = 20,
            Volumes =
            [
                new Volume { UsageData = new UsageData { Size = 5 } },
                new Volume { UsageData = new UsageData { Size = -1 } }
            ]
        });

        Assert.Equal(20, result.ImageUsedBytes);
        Assert.Null(result.VolumeUsedBytes);
    }

    [Fact]
    public async Task GetAsync_ShouldThrottleFailedDockerStorageUsageRequests()
    {
        var dockerClient = new Mock<IDockerClient>();
        dockerClient
            .Setup(client => client.SystemDataUsage(
                It.IsAny<IEnumerable<Anonymous>>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("Docker is unavailable"));

        var provider = new DockerStorageUsageProvider(
            dockerClient.Object,
            NullLogger<DockerStorageUsageProvider>.Instance,
            new TestTimeProvider(DateTimeOffset.Parse("2026-01-01T00:00:00Z")));

        var first = await provider.GetAsync(TestContext.Current.CancellationToken);
        var cached = await provider.GetAsync(TestContext.Current.CancellationToken);

        Assert.Equal(new DockerStorageUsage(null, null), first);
        Assert.Same(first, cached);
        dockerClient.Verify(
            client => client.SystemDataUsage(
                It.IsAny<IEnumerable<Anonymous>>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    private sealed class TestTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan value) => _utcNow += value;
    }
}
