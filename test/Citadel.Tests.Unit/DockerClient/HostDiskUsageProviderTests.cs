using Hosting.DockerClient.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace Tests.Unit.DockerClient;

public sealed class HostDiskUsageProviderTests
{
    [Fact]
    public void TryResolveHostPath_ShouldResolveDockerRootUnderHostMount()
    {
        var hostRoot = Path.Combine(Path.GetTempPath(), "citadel-host");

        var resolved = HostDiskUsageProvider.TryResolveHostPath(
            hostRoot,
            "/mnt/docker-data",
            out var path);

        Assert.True(resolved);
        Assert.Equal(
            Path.GetFullPath(Path.Combine(hostRoot, "mnt", "docker-data")),
            path);
    }

    [Fact]
    public void TryResolveHostPath_ShouldUseHostRootWhenDockerRootIsMissing()
    {
        var hostRoot = Path.Combine(Path.GetTempPath(), "citadel-host");

        var resolved = HostDiskUsageProvider.TryResolveHostPath(
            hostRoot,
            null,
            out var path);

        Assert.True(resolved);
        Assert.Equal(Path.GetFullPath(hostRoot), path);
    }

    [Fact]
    public void TryResolveHostPath_ShouldRejectRelativeHostRoot()
    {
        var resolved = HostDiskUsageProvider.TryResolveHostPath(
            "relative-host",
            "/var/lib/docker",
            out _);

        Assert.False(resolved);
    }

    [Fact]
    public void TryResolveHostPath_ShouldPreserveWhitespaceInPathSegments()
    {
        var hostRoot = Path.Combine(Path.GetTempPath(), "citadel-host");

        var resolved = HostDiskUsageProvider.TryResolveHostPath(
            hostRoot,
            "/mnt/ docker-data",
            out var path);

        Assert.True(resolved);
        Assert.Equal(
            Path.GetFullPath(Path.Combine(hostRoot, "mnt", " docker-data")),
            path);
    }

    [Theory]
    [InlineData("var/lib/docker")]
    [InlineData("/var/lib/../docker")]
    [InlineData("/var\\lib\\docker")]
    [InlineData("/var/lib/docker\0escape")]
    public void TryResolveHostPath_ShouldRejectUnsafeDockerRoots(string dockerRoot)
    {
        var resolved = HostDiskUsageProvider.TryResolveHostPath(
            Path.GetTempPath(),
            dockerRoot,
            out _);

        Assert.False(resolved);
    }

    [Fact]
    public void TryCalculateUsage_ShouldReturnExactBytesAndPercent()
    {
        var result = HostDiskUsageProvider.TryCalculateUsage(
            fragmentSize: 4096,
            blockSize: 1024,
            blocks: 100,
            blocksFree: 25,
            out var usage);

        Assert.True(result);
        Assert.Equal(409_600, usage.TotalBytes);
        Assert.Equal(307_200, usage.UsedBytes);
        Assert.Equal(75d, usage.UsagePercent);
    }

    [Fact]
    public void TryCalculateUsage_ShouldUseBlockSizeWhenFragmentSizeIsZero()
    {
        var result = HostDiskUsageProvider.TryCalculateUsage(
            fragmentSize: 0,
            blockSize: 1024,
            blocks: 10,
            blocksFree: 4,
            out var usage);

        Assert.True(result);
        Assert.Equal(10_240, usage.TotalBytes);
        Assert.Equal(6_144, usage.UsedBytes);
        Assert.Equal(60d, usage.UsagePercent);
    }

    [Theory]
    [InlineData(0UL, 0UL, 1UL, 0UL)]
    [InlineData(1UL, 1UL, 0UL, 0UL)]
    [InlineData(1UL, 1UL, 1UL, 2UL)]
    [InlineData(ulong.MaxValue, 1UL, 2UL, 0UL)]
    public void TryCalculateUsage_ShouldRejectInvalidCapacity(
        ulong fragmentSize,
        ulong blockSize,
        ulong blocks,
        ulong blocksFree)
    {
        Assert.False(HostDiskUsageProvider.TryCalculateUsage(
            fragmentSize,
            blockSize,
            blocks,
            blocksFree,
            out _));
    }

    [Fact]
    public void Read_ShouldReturnFilesystemCapacityOnLinux()
    {
        if (!OperatingSystem.IsLinux())
            return;

        var provider = new HostDiskUsageProvider(
            NullLogger<HostDiskUsageProvider>.Instance,
            Path.GetTempPath());

        var result = provider.Read("/");

        Assert.NotNull(result);
        Assert.True(result.Value.TotalBytes > 0);
        Assert.InRange(result.Value.UsagePercent, 0, 100);
    }

    [Fact]
    public void Read_ShouldReturnNullWhenHostMountIsMissing()
    {
        var provider = new HostDiskUsageProvider(
            NullLogger<HostDiskUsageProvider>.Instance,
            Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));

        Assert.Null(provider.Read("/"));
    }
}
