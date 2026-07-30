using Hosting.Common;
using Hosting.Common.ErrorTypes;
using Hosting.DockerClient.Extensions;
using Hosting.DockerClient.HttpClient;
using Hosting.DockerClient.Mappers;
using Hosting.DockerClient.Models.Images;
using Hosting.DockerClient.Serializer;
using LightResults;
using Refit;
using System.Formats.Tar;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;

namespace Hosting.DockerClient.Services;

public interface IImageService
{
    Task<Result<ImageSummary>> GetAsync(string imageId, CancellationToken cancellationToken);
    Task<Result<IEnumerable<ImageSummary>>> ListAsync(CancellationToken cancellationToken);
    Task<Result<ImageInspectResult>> InspectAsync(string imageId, CancellationToken cancellationToken);
    Task<Result<DeleteImageResult>> DeleteAsync(DeleteImageCommand command, CancellationToken cancellationToken);
    Task<Result<IEnumerable<HistoryResponseItem>>> HistoryAsync(string imageId, CancellationToken cancellationToken);
    Task<Result<ExposedPortsResult>> GetExposedPortsAsync(string imageId, CancellationToken cancellationToken);
    Task<Result<DistributionInspect>> DistributionInspectAsync(string name, string? auth, CancellationToken cancellationToken);
    Task<Result<BuildHostCheckResult>> CheckBuildHostAsync(CancellationToken cancellationToken);

    IAsyncEnumerable<JSONMessage> StreamPullImage(PullImageStreamCommand command, CancellationToken cancellationToken);
    IAsyncEnumerable<JSONMessage> StreamBuildImage(BuildImageStreamCommand command, CancellationToken cancellationToken);
    IAsyncEnumerable<JSONMessage> StreamPushImage(PushImageStreamCommand command, CancellationToken cancellationToken);
}

internal class ImageService(
    IDockerClient dockerClient,
    IStreamService streamUtilService,
    IDockerConnection dockerConnection) : IImageService
{
    public async Task<Result<ImageSummary>> GetAsync(string imageId, CancellationToken cancellationToken)
    {
        try
        {
            var containersFilter = new Dictionary<string, IDictionary<string, bool>>
            {
                ["ancestor"] = new Dictionary<string, bool>
                {
                    [imageId] = true
                }
            };

            var imageTask = dockerClient.ImageInspect(name: imageId, manifests: false, cancellationToken: cancellationToken);
            var containersTask = dockerClient.ContainerList(true, null, null, filters: JsonSerializer.Serialize(containersFilter, FilterJsonContext.Default.DictionaryStringIDictionaryStringBoolean), cancellationToken);

            var image = await imageTask;
            var containers = await containersTask;

            if (image == null)
            {
                return Result.Failure<ImageSummary>(new NotFoundError($"Image with ID {imageId} not found."));
            }

            return new ImageSummary()
            {
                Id = image.Id,
                Containers = containers.Count,
                Created = string.IsNullOrEmpty(image?.Created) ? 0:(int)Helpers.ParseToUnixSeconds(image.Created.AsSpan()),
                ParentId = image?.Parent,
                RepoDigests = image?.RepoDigests ?? [],
                RepoTags = image?.RepoTags ?? [],
                Size = image?.Size ?? 0,
                VirtualSize = image?.VirtualSize ?? 0,
                Labels = image?.Config?.Labels ?? new Dictionary<string, string>()
            };
        }
        catch (ApiException ex)
        {
            return ex.ToError<ImageSummary>();
        }
        catch (Exception ex)
        {
            return Result.Failure<ImageSummary>(new InternalServerError(ex.Message));
        }
    }

    public async Task<Result<IEnumerable<ImageSummary>>> ListAsync(CancellationToken cancellationToken)
    {
        try
        {
            var imagesTask = dockerClient.ImageList(all: true, filters: null, shared_size: null, digests: null, manifests: null, cancellationToken: cancellationToken);
            var containersTask = dockerClient.ContainerList(true, null, null, null, cancellationToken);

            var images = await imagesTask;
            var containers = await containersTask;

            var containerCounts = new Dictionary<string, int>(containers.Count);

            foreach (var container in containers)
            {
                ref int count = ref CollectionsMarshal.GetValueRefOrAddDefault(containerCounts, container.ImageID, out _);
                count++;
            }

            // Modify images in-place without creating a new collection
            foreach (var image in images)
            {
                image.Containers = containerCounts.TryGetValue(image.Id, out var count) ? count : 0;
            }

            // Return the original collection without unnecessary copying
            return images.OrderByDescending(c => c.Created).ToList();
        }
        catch (ApiException ex)
        {
            return ex.ToError<IEnumerable<ImageSummary>>();
        }
        catch (Exception ex)
        {
            return Result.Failure<IEnumerable<ImageSummary>>(new InternalServerError(ex.Message));
        }
    }

    public async Task<Result<BuildHostCheckResult>> CheckBuildHostAsync(CancellationToken cancellationToken)
    {
        try
        {
            await dockerClient.SystemPing(cancellationToken);
            var version = await dockerClient.SystemVersion(cancellationToken);
            var buildKitVersion = version.Components?
                .FirstOrDefault(static component => string.Equals(component.Name, "BuildKit", StringComparison.OrdinalIgnoreCase))?
                .Version;

            return new BuildHostCheckResult(
                Available: true,
                DockerVersion: version.Version,
                ApiVersion: version.ApiVersion,
                OperatingSystem: version.Os,
                Architecture: version.Arch,
                BuildKitVersion: buildKitVersion);
        }
        catch (ApiException ex)
        {
            return ex.ToError<BuildHostCheckResult>();
        }
        catch (Exception ex)
        {
            return Result.Failure<BuildHostCheckResult>(new InternalServerError(ex.Message));
        }
    }

    public async Task<Result<DeleteImageResult>> DeleteAsync(DeleteImageCommand command, CancellationToken cancellationToken)
    {
        try
        {
            // Create tasks for each image deletion
            var deleteTasks = command.Ids.Select(async id =>
            {
                var reply = await dockerClient.ImageDelete(id, command.Force, command.NoPrune, cancellationToken);
                return reply.Map();
            });

            // Wait for all tasks to complete
            var replies = await Task.WhenAll(deleteTasks);

            return new DeleteImageResult(replies.SelectMany(s => s.Items));
        }
        catch (ApiException ex)
        {
            return ex.ToError<DeleteImageResult>();
        }
        catch (Exception ex)
        {
            return Result.Failure<DeleteImageResult>(new InternalServerError(ex.Message));
        }
    }

    public async Task<Result<ImageInspectResult>> InspectAsync(string imageId, CancellationToken cancellationToken)
    {
        try
        {
            var filters = new Dictionary<string, IDictionary<string, bool>>
            {
                ["ancestor"] = new Dictionary<string, bool>
                {
                    [imageId] = true
                }
            };
            
            var inspectTask = dockerClient.ImageInspect(imageId, null, cancellationToken: cancellationToken);
            var historyTask = dockerClient.ImageHistory(imageId, null, cancellationToken: cancellationToken);
            var containerTask = dockerClient.ContainerList(all: true, limit: null, size: null, filters: JsonSerializer.Serialize(filters, FilterJsonContext.Default.DictionaryStringIDictionaryStringBoolean), cancellationToken: cancellationToken);
            
            var inspect = await inspectTask;
            var history = await historyTask;
            var containers = await containerTask;

            List<ContainerImage> containerList = new(containers.Count);
            foreach (var container in containers)
            {
                containerList.Add(new ContainerImage(
                    Id: container.Id,
                    Name: container.Names?.ElementAt(0) ?? "",
                    State: container.State ?? ContainerSummaryState.Exited,
                    Volumes: [.. container.Mounts.Select(s => s.Name).Where(s => s != null)],
                    Networks: container.NetworkSettings.Networks.ToDictionary(n => n.Key, n => string.IsNullOrEmpty(n.Value.NetworkID) ? n.Key : n.Value.NetworkID),
                    Ports: container.Ports?.Map() ?? []
                    ));
            }

            return new ImageInspectResult(
                Id: inspect.Id,
                Size: inspect.Size ?? 0,
                Os : inspect.Os ?? "unknown",
                Architecture: inspect.Architecture ?? "unknown",
                Created: inspect.Created,
                Env: inspect.Config?.Env ?? Array.Empty<string>(),
                Cmd: inspect.Config?.Cmd ?? Array.Empty<string>(),
                RepoTags: inspect.RepoTags ?? Array.Empty<string>(),
                Containers: containerList,
                Volumes: inspect.Config?.Volumes?.Keys.ToList() ?? [],
                ExposedPorts: inspect.Config?.ExposedPorts?.Keys.ToList() ?? [],
                Layers: history ?? [],
                Labels: inspect.Config?.Labels ?? new Dictionary<string, string>(),
                User: inspect.Config?.User,
                WorkingDir: inspect.Config?.WorkingDir,
                EntryPoint: inspect.Config?.Entrypoint,
                StopSignal: inspect.Config?.StopSignal
                );
        }
        catch (ApiException ex)
        {
            return ex.ToError<ImageInspectResult>();
        }
        catch (Exception ex)
        {
            return Result.Failure<ImageInspectResult>(ex.Message);
        }
    }

    public async IAsyncEnumerable<JSONMessage> StreamPullImage(PullImageStreamCommand command, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // This producer/consumer pattern is used to catch stream exceptions and return a friendly error to the user.
        var channel = Channel.CreateBounded<JSONMessage>(new BoundedChannelOptions(100)
        {
            SingleReader = true,
            SingleWriter = true
        });

        _ = Produce(channel.Writer, command, cancellationToken);

        await foreach (var item in channel.Reader.ReadAllAsync(cancellationToken))
        {
            yield return item;
        }
    }

    public async IAsyncEnumerable<JSONMessage> StreamBuildImage(
        BuildImageStreamCommand command,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var channel = Channel.CreateBounded<JSONMessage>(new BoundedChannelOptions(100)
        {
            SingleReader = true,
            SingleWriter = true
        });

        _ = ProduceBuild(channel.Writer, command, cancellationToken);

        await foreach (var item in channel.Reader.ReadAllAsync(cancellationToken))
        {
            yield return item;
        }
    }

    public async IAsyncEnumerable<JSONMessage> StreamPushImage(
        PushImageStreamCommand command,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var channel = Channel.CreateBounded<JSONMessage>(new BoundedChannelOptions(100)
        {
            SingleReader = true,
            SingleWriter = true
        });

        _ = ProducePush(channel.Writer, command, cancellationToken);

        await foreach (var item in channel.Reader.ReadAllAsync(cancellationToken))
        {
            yield return item;
        }
    }

    private async Task<Stream> OpenDockerApiStreamAsync(
        string pathAndQuery,
        Stream requestBody,
        string? contentType,
        string registryHeaderName,
        string? registryHeaderValue,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"http://localhost{pathAndQuery}"));
        var content = new StreamContent(requestBody);
        content.Headers.ContentLength = requestBody.CanSeek ? requestBody.Length : 0;
        if (!string.IsNullOrWhiteSpace(contentType))
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
        request.Content = content;

        if (!string.IsNullOrWhiteSpace(registryHeaderValue))
            request.Headers.TryAddWithoutValidation(registryHeaderName, registryHeaderValue);

        return await dockerConnection.OpenHijackedStreamAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private async Task ProduceBuild(
        ChannelWriter<JSONMessage> writer,
        BuildImageStreamCommand command,
        CancellationToken cancellationToken)
    {
        var archivePath = Path.Combine(Path.GetTempPath(), "citadel-build-contexts", $"{Guid.NewGuid():N}.tar");
        Directory.CreateDirectory(Path.GetDirectoryName(archivePath)!);

        try
        {
            var context = command.ContextArchive is { Length: > 0 }
                ? new DockerBuildContext(command.DockerfileArchivePath ?? command.DockerfilePath)
                : await BuildContextArchive.CreateAsync(
                    command.ContextDirectory,
                    command.DockerfilePath,
                    archivePath,
                    cancellationToken);

            await using Stream archive = command.ContextArchive is { Length: > 0 } contextArchive
                ? new MemoryStream(contextArchive, writable: false)
                : System.IO.File.OpenRead(archivePath);
            await using var buildKitSession = await StartBuildKitSessionAsync(command, cancellationToken).ConfigureAwait(false);
            var streamTask = OpenDockerApiStreamAsync(
                BuildImageBuildPath(command, context.DockerfileEntryName, buildKitSession?.Id),
                archive,
                contentType: "application/x-tar",
                registryHeaderName: "X-Registry-Config",
                registryHeaderValue: BuildRegistryConfigHeader(command.RegistryAuth, command.RegistryHost),
                cancellationToken);

            await foreach (var message in streamUtilService.MonitorStreamForMessagesAsync(
                               streamTask,
                               BuildImageJsonContext.Default.JSONMessage,
                               cancellationToken))
            {
                TruncateMessage(message, command.MaxLineBytes);
                await writer.WriteAsync(message, cancellationToken).ConfigureAwait(false);
            }

            writer.TryComplete();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            writer.TryComplete();
        }
        catch (Exception ex)
        {
            writer.TryWrite(ErrorMessage(ex.Message));
            writer.TryComplete();
        }
        finally
        {
            TryDeleteFile(archivePath);
        }
    }

    private async Task ProducePush(
        ChannelWriter<JSONMessage> writer,
        PushImageStreamCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            if (!TrySplitImageReference(command.ImageReference, out var name, out var tag))
            {
                writer.TryWrite(ErrorMessage($"Image reference '{command.ImageReference}' is invalid."));
                writer.TryComplete();
                return;
            }

            var streamTask = OpenDockerApiStreamAsync(
                BuildImagePushPath(name, tag),
                Stream.Null,
                contentType: null,
                registryHeaderName: "X-Registry-Auth",
                registryHeaderValue: command.RegistryAuth,
                cancellationToken);

            await foreach (var message in streamUtilService.MonitorStreamForMessagesAsync(
                               streamTask,
                               BuildImageJsonContext.Default.JSONMessage,
                               cancellationToken))
            {
                TruncateMessage(message, maxLineBytes: 16_384);
                await writer.WriteAsync(message, cancellationToken).ConfigureAwait(false);
            }

            writer.TryComplete();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            writer.TryComplete();
        }
        catch (Exception ex)
        {
            writer.TryWrite(ErrorMessage(ex.Message));
            writer.TryComplete();
        }
    }

    private async Task<BuildKitSecretSession?> StartBuildKitSessionAsync(
        BuildImageStreamCommand command,
        CancellationToken cancellationToken)
    {
        if (command.Secrets is not { Count: > 0 })
            return null;

        foreach (var secret in command.Secrets)
        {
            if (Encoding.UTF8.GetByteCount(secret.Value) > BuildKitSecretSession.MaxSecretBytes)
                throw new InvalidOperationException($"Build secret '{secret.Id}' exceeds the BuildKit secret size limit of {BuildKitSecretSession.MaxSecretBytes} bytes.");
        }

        var session = new BuildKitSecretSession(dockerConnection, command.Secrets);
        try
        {
            await session.StartAsync(cancellationToken).ConfigureAwait(false);
            return session;
        }
        catch
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static string BuildImageBuildPath(BuildImageStreamCommand command, string dockerfileEntryName, string? sessionId)
    {
        var query = new List<KeyValuePair<string, string>>
        {
            new("dockerfile", dockerfileEntryName),
            new("rm", "true"),
            new("forcerm", "true"),
            new("version", "2")
        };

        foreach (var tag in command.Tags)
            query.Add(new KeyValuePair<string, string>("t", tag));

        if (!string.IsNullOrWhiteSpace(command.Target))
            query.Add(new KeyValuePair<string, string>("target", command.Target));

        if (!string.IsNullOrWhiteSpace(sessionId))
            query.Add(new KeyValuePair<string, string>("session", sessionId));

        if (command.BuildArgs.Count > 0)
        {
            query.Add(new KeyValuePair<string, string>(
                "buildargs",
                JsonSerializer.Serialize(command.BuildArgs, BuildImageJsonContext.Default.IReadOnlyDictionaryStringString)));
        }

        return "/build?" + string.Join("&", query.Select(static kv =>
            $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));
    }

    private static string BuildImagePushPath(string imageName, string tag)
        => $"/images/{Uri.EscapeDataString(imageName)}/push?tag={Uri.EscapeDataString(tag)}";

    private static string? BuildRegistryConfigHeader(string? registryAuth, string? registryHost)
    {
        if (string.IsNullOrWhiteSpace(registryAuth) || string.IsNullOrWhiteSpace(registryHost))
            return null;

        var authConfigJson = Encoding.UTF8.GetString(Convert.FromBase64String(registryAuth));
        var registryConfigJson = $$"""
        {
            "{{registryHost}}": {{authConfigJson}}
        }
        """;
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(registryConfigJson));
    }

    private static bool TrySplitImageReference(string imageReference, out string name, out string tag)
    {
        name = string.Empty;
        tag = "latest";

        var lastSlash = imageReference.LastIndexOf('/');
        var lastColon = imageReference.LastIndexOf(':');
        if (lastColon > lastSlash)
        {
            name = imageReference[..lastColon];
            tag = imageReference[(lastColon + 1)..];
        }
        else
        {
            name = imageReference;
        }

        return !string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(tag);
    }

    private static void TruncateMessage(JSONMessage message, int maxLineBytes)
    {
        message.Stream = Truncate(message.Stream, maxLineBytes);
        message.Status = Truncate(message.Status, maxLineBytes);
        message.ProgressMessage = Truncate(message.ProgressMessage, maxLineBytes);
        message.ErrorMessage = Truncate(message.ErrorMessage, maxLineBytes);
        if (message.Error is not null)
            message.Error.Message = Truncate(message.Error.Message, maxLineBytes);
    }

    private static string Truncate(string? value, int maxLineBytes)
        => string.IsNullOrEmpty(value) || value.Length <= maxLineBytes ? value ?? string.Empty : value[..maxLineBytes] + "...";

    private static JSONMessage ErrorMessage(string message)
        => new()
        {
            Error = new JSONError { Code = 500, Message = message },
            ErrorMessage = message,
            Status = "error"
        };

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (System.IO.File.Exists(path))
                System.IO.File.Delete(path);
        }
        catch
        {
        }
    }

    private async Task Produce(ChannelWriter<JSONMessage> writer, PullImageStreamCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var streamTask = dockerClient.ImageCreate(command.FromImage, command.FromSrc, command.Repo, command.Tag, null, command.Changes, "", null, command.Auth, cancellationToken);

            await foreach (var message in streamUtilService.MonitorStreamForMessagesAsync<JSONMessage>(
                streamTask, PullImageJsonContext.Default.JSONMessage, cancellationToken))
            {
                if (!writer.TryWrite(message))
                {
                    await writer.WriteAsync(message, cancellationToken).ConfigureAwait(false);
                }
            }

            writer.TryComplete();
        }
        catch (Exception ex)
        {
            writer.TryWrite(new JSONMessage
            {
                Error = new JSONError { Code = 500, Message = ex.Message },
                ErrorMessage = ex.Message,
                Status = "error"
            });
            writer.TryComplete();
        }
    }

    public async Task<Result<IEnumerable<HistoryResponseItem>>> HistoryAsync(string imageId, CancellationToken cancellationToken)
    {
        try
        {
            var response = await dockerClient.ImageHistory(imageId, null, cancellationToken: cancellationToken);
            return Result.Success<IEnumerable<HistoryResponseItem>>(response);
        }
        catch (ApiException ex)
        {
            return ex.ToError<IEnumerable<HistoryResponseItem>>();
        }
        catch (Exception ex)
        {
            return Result.Failure<IEnumerable<HistoryResponseItem>>(ex.Message);
        }
    }

    public async Task<Result<ExposedPortsResult>> GetExposedPortsAsync(string imageId, CancellationToken cancellationToken)
    {
        try
        {
            var inspectTask = dockerClient.ImageInspect(imageId, null, cancellationToken);
            
            var inspect = await inspectTask;

            List<string> exposedPortList = [.. inspect.Config.ExposedPorts?.Select(s => s.Key) ?? []];
           
            return new ExposedPortsResult(Ports: exposedPortList);
        }
        catch (ApiException ex)
        {
            return ex.ToError<ExposedPortsResult>();
        }
        catch (Exception ex)
        {
            return Result.Failure<ExposedPortsResult>(ex.Message);
        }
    }

    public async Task<Result<DistributionInspect>> DistributionInspectAsync(string name, string? auth, CancellationToken cancellationToken)
    {
        try
        {
            return await dockerClient.DistributionInspect(name, auth, cancellationToken);
        }
        catch (ApiException ex)
        {
            return ex.ToError<DistributionInspect>();
        }
        catch (Exception ex)
        {
            return Result.Failure<DistributionInspect>(ex.Message);
        }
    }
}

public sealed record DockerBuildContext(string DockerfileEntryName);

public static class BuildContextArchive
{
    private const string ExternalDockerfileEntryName = ".citadel/Dockerfile";

    public static async Task<DockerBuildContext> CreateAsync(
        string contextDirectory,
        string dockerfilePath,
        string archivePath,
        CancellationToken cancellationToken)
    {
        var contextRoot = EnsureTrailingSeparator(Path.GetFullPath(contextDirectory));
        var dockerfileFullPath = Path.GetFullPath(dockerfilePath);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var dockerfileInContext = dockerfileFullPath.StartsWith(contextRoot, comparison);
        var dockerfileEntryName = dockerfileInContext
            ? ToArchivePath(Path.GetRelativePath(contextRoot, dockerfileFullPath))
            : ExternalDockerfileEntryName;
        var ignore = DockerIgnoreMatcher.Load(contextRoot);

        await using var archive = System.IO.File.Create(archivePath);
        await using var writer = new TarWriter(archive, TarEntryFormat.Gnu, leaveOpen: false);

        foreach (var directory in Directory.EnumerateDirectories(contextRoot, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var relative = Path.GetRelativePath(contextRoot, directory);
            var archiveName = ToArchivePath(relative).TrimEnd('/') + "/";
            if (ignore.IsIgnored(archiveName.TrimEnd('/')))
                continue;

            await writer.WriteEntryAsync(directory, archiveName, cancellationToken).ConfigureAwait(false);
        }

        foreach (var file in Directory.EnumerateFiles(contextRoot, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var relative = Path.GetRelativePath(contextRoot, file);
            var archiveName = ToArchivePath(relative);
            if (!archiveName.Equals(dockerfileEntryName, StringComparison.Ordinal) && ignore.IsIgnored(archiveName))
                continue;

            await writer.WriteEntryAsync(file, archiveName, cancellationToken).ConfigureAwait(false);
        }

        if (!dockerfileInContext)
            await writer.WriteEntryAsync(dockerfileFullPath, ExternalDockerfileEntryName, cancellationToken).ConfigureAwait(false);

        return new DockerBuildContext(dockerfileEntryName);
    }

    public static async Task<(byte[] Archive, DockerBuildContext Context)> CreateBytesAsync(
        string contextDirectory,
        string dockerfilePath,
        CancellationToken cancellationToken)
    {
        var archivePath = Path.Combine(Path.GetTempPath(), "citadel-build-contexts", $"{Guid.NewGuid():N}.tar");
        Directory.CreateDirectory(Path.GetDirectoryName(archivePath)!);

        try
        {
            var context = await CreateAsync(contextDirectory, dockerfilePath, archivePath, cancellationToken).ConfigureAwait(false);
            var archive = await System.IO.File.ReadAllBytesAsync(archivePath, cancellationToken).ConfigureAwait(false);
            return (archive, context);
        }
        finally
        {
            TryDeleteFile(archivePath);
        }
    }

    private static string EnsureTrailingSeparator(string path)
        => path.EndsWith(Path.DirectorySeparatorChar) || path.EndsWith(Path.AltDirectorySeparatorChar)
            ? path
            : path + Path.DirectorySeparatorChar;

    private static string ToArchivePath(string path)
        => path.Replace(Path.DirectorySeparatorChar, '/').Replace(Path.AltDirectorySeparatorChar, '/');

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (System.IO.File.Exists(path))
                System.IO.File.Delete(path);
        }
        catch
        {
        }
    }
}

internal sealed class DockerIgnoreMatcher
{
    private static readonly string[] AlwaysIgnoredDirectories = [".git"];
    private readonly IReadOnlyList<DockerIgnoreRule> rules;

    private DockerIgnoreMatcher(IReadOnlyList<DockerIgnoreRule> rules)
    {
        this.rules = rules;
    }

    public static DockerIgnoreMatcher Load(string contextRoot)
    {
        var path = Path.Combine(contextRoot, ".dockerignore");
        if (!System.IO.File.Exists(path))
            return new DockerIgnoreMatcher([]);

        var rules = new List<DockerIgnoreRule>();
        foreach (var rawLine in System.IO.File.ReadLines(path))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
                continue;

            var include = line.StartsWith('!');
            if (include)
                line = line[1..].Trim();

            if (line.Length == 0)
                continue;

            rules.Add(new DockerIgnoreRule(NormalizePattern(line), include));
        }

        return new DockerIgnoreMatcher(rules);
    }

    public bool IsIgnored(string relativePath)
    {
        var normalized = relativePath.TrimStart('/').Replace('\\', '/');
        if (AlwaysIgnoredDirectories.Any(dir =>
                normalized.Equals(dir, StringComparison.Ordinal)
                || normalized.StartsWith(dir + "/", StringComparison.Ordinal)))
        {
            return true;
        }

        var ignored = false;
        foreach (var rule in rules)
        {
            if (Matches(rule.Pattern, normalized))
                ignored = !rule.Include;
        }

        return ignored;
    }

    private static string NormalizePattern(string pattern)
        => pattern.Trim()
            .TrimStart('/')
            .Replace('\\', '/');

    private static bool Matches(string pattern, string path)
    {
        if (pattern.EndsWith('/'))
        {
            var dir = pattern.TrimEnd('/');
            return path.Equals(dir, StringComparison.Ordinal)
                   || path.StartsWith(dir + "/", StringComparison.Ordinal)
                   || path.Contains("/" + dir + "/", StringComparison.Ordinal);
        }

        if (pattern.Contains('*'))
            return WildcardMatches(pattern, path) || WildcardMatches("**/" + pattern, path);

        return path.Equals(pattern, StringComparison.Ordinal)
               || path.StartsWith(pattern + "/", StringComparison.Ordinal)
               || path.EndsWith("/" + pattern, StringComparison.Ordinal);
    }

    private static bool WildcardMatches(string pattern, string path)
    {
        var escaped = System.Text.RegularExpressions.Regex.Escape(pattern)
            .Replace("\\*\\*", ".*", StringComparison.Ordinal)
            .Replace("\\*", "[^/]*", StringComparison.Ordinal);
        return System.Text.RegularExpressions.Regex.IsMatch(path, "^" + escaped + "$");
    }

    private sealed record DockerIgnoreRule(string Pattern, bool Include);
}

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Default)]
[JsonSerializable(typeof(JSONMessage))]
[JsonSerializable(typeof(JSONProgress))]
[JsonSerializable(typeof(JSONError))]
[JsonSerializable(typeof(IReadOnlyDictionary<string, string>))]
internal partial class BuildImageJsonContext : JsonSerializerContext
{
}
