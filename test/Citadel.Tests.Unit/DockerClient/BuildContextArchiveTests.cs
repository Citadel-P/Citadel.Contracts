using Hosting.DockerClient.Services;
using System.Formats.Tar;

namespace Tests.Unit.DockerClient;

public sealed class BuildContextArchiveTests
{
    [Fact]
    public async Task CreateBytesAsync_Should_Stop_When_Archive_Limit_Is_Exceeded()
    {
        var contextDirectory = CreateContext(payloadBytes: 128 * 1024);

        try
        {
            await Assert.ThrowsAsync<BuildContextSizeLimitExceededException>(() =>
                BuildContextArchive.CreateBytesAsync(
                    contextDirectory,
                    Path.Combine(contextDirectory, "Dockerfile"),
                    maximumArchiveBytes: 16 * 1024,
                    TestContext.Current.CancellationToken));
        }
        finally
        {
            Directory.Delete(contextDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task CreateBytesAsync_Should_Return_Bounded_Archive()
    {
        var contextDirectory = CreateContext(payloadBytes: 128);
        const int maximumBytes = 64 * 1024;

        try
        {
            var result = await BuildContextArchive.CreateBytesAsync(
                contextDirectory,
                Path.Combine(contextDirectory, "Dockerfile"),
                maximumBytes,
                TestContext.Current.CancellationToken);

            Assert.InRange(result.Archive.Length, 1, maximumBytes);
            Assert.Equal("Dockerfile", result.Context.DockerfileEntryName);
        }
        finally
        {
            Directory.Delete(contextDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task CreateBytesAsync_Should_Not_Follow_Directory_Symbolic_Links()
    {
        if (OperatingSystem.IsWindows())
            return;

        var contextDirectory = CreateContext(payloadBytes: 128);
        var externalDirectory = Path.Combine(
            Path.GetTempPath(),
            $"citadel-build-context-external-{Guid.NewGuid():N}");
        Directory.CreateDirectory(externalDirectory);
        File.WriteAllText(Path.Combine(externalDirectory, "secret.txt"), "outside context");
        Directory.CreateSymbolicLink(
            Path.Combine(contextDirectory, "external-link"),
            externalDirectory);

        try
        {
            var result = await BuildContextArchive.CreateBytesAsync(
                contextDirectory,
                Path.Combine(contextDirectory, "Dockerfile"),
                64 * 1024,
                TestContext.Current.CancellationToken);

            using var archive = new MemoryStream(result.Archive);
            using var reader = new TarReader(archive);
            var entryNames = new List<string>();
            while (await reader.GetNextEntryAsync(
                       copyData: false,
                       TestContext.Current.CancellationToken) is { } entry)
            {
                entryNames.Add(entry.Name);
            }

            Assert.Contains(entryNames, name => name.TrimEnd('/') == "external-link");
            Assert.DoesNotContain(
                entryNames,
                name => name.Contains("secret.txt", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(contextDirectory, recursive: true);
            Directory.Delete(externalDirectory, recursive: true);
        }
    }

    private static string CreateContext(int payloadBytes)
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"citadel-build-context-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "Dockerfile"), "FROM scratch");
        File.WriteAllBytes(Path.Combine(directory, "payload.bin"), new byte[payloadBytes]);
        return directory;
    }
}
