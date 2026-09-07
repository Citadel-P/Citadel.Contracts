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
            // Docker exposes image deletion as one request per image. Run the batch in
            // order so a large prune cannot create unbounded concurrent daemon calls.
            var replies = new List<DeleteImageItemResult>();
            foreach (var id in command.Ids)
            {
                var reply = await dockerClient.ImageDelete(id, command.Force, command.NoPrune, cancellationToken);
                replies.AddRange(reply.Map().Items);
            }

            return new DeleteImageResult(replies);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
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

        using var producerCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var producer = Produce(channel.Writer, command, producerCancellation.Token);
        try
        {
            await foreach (var item in channel.Reader.ReadAllAsync(cancellationToken))
                yield return item;
        }
        finally
        {
            await producerCancellation.CancelAsync().ConfigureAwait(false);
            await producer.ConfigureAwait(false);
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

        using var producerCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var producer = ProduceBuild(channel.Writer, command, producerCancellation.Token);
        try
        {
            await foreach (var item in channel.Reader.ReadAllAsync(cancellationToken))
                yield return item;
        }
        finally
        {
            await producerCancellation.CancelAsync().ConfigureAwait(false);
            await producer.ConfigureAwait(false);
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

        using var producerCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var producer = ProducePush(channel.Writer, command, producerCancellation.Token);
        try
        {
            await foreach (var item in channel.Reader.ReadAllAsync(cancellationToken))
                yield return item;
        }
        finally
        {
            await producerCancellation.CancelAsync().ConfigureAwait(false);
            await producer.ConfigureAwait(false);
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
                // Docker requires an auth JSON object even for anonymous registries.
                registryHeaderValue: string.IsNullOrWhiteSpace(command.RegistryAuth) ? "e30=" : command.RegistryAuth,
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
        CancellationToken cancellationToken,
        long? maximumArchiveBytes = null)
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
        await using var limitedArchive = maximumArchiveBytes.HasValue
            ? new LimitedWriteStream(archive, maximumArchiveBytes.Value)
            : null;
        await using var writer = new TarWriter(
            (Stream?)limitedArchive ?? archive,
            TarEntryFormat.Gnu,
            leaveOpen: true);

        var directories = new Stack<string>();
        directories.Push(contextRoot);
        while (directories.TryPop(out var directory))
        {
            foreach (var entryPath in Directory.EnumerateFileSystemEntries(directory))
            {
                cancellationToken.ThrowIfCancellationRequested();

                var attributes = System.IO.File.GetAttributes(entryPath);
                var isDirectory = (attributes & FileAttributes.Directory) != 0;
                var isLink = (attributes & FileAttributes.ReparsePoint) != 0;
                var archiveName = ToArchivePath(Path.GetRelativePath(contextRoot, entryPath));

                if (isDirectory)
                {
                    if (!ignore.IsIgnored(archiveName))
                    {
                        await writer.WriteEntryAsync(
                                entryPath,
                                archiveName.TrimEnd('/') + "/",
                                cancellationToken)
                            .ConfigureAwait(false);
                    }

                    if (!isLink && ignore.ShouldTraverseDirectory(archiveName))
                        directories.Push(entryPath);

                    continue;
                }

                if (!archiveName.Equals(dockerfileEntryName, StringComparison.Ordinal) &&
                    !archiveName.Equals(".dockerignore", StringComparison.Ordinal) &&
                    ignore.IsIgnored(archiveName))
                {
                    continue;
                }

                await WriteFileEntryAsync(writer, entryPath, archiveName, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        if (!dockerfileInContext)
            await WriteFileEntryAsync(
                    writer,
                    dockerfileFullPath,
                    ExternalDockerfileEntryName,
                    cancellationToken)
                .ConfigureAwait(false);

        return new DockerBuildContext(dockerfileEntryName);
    }

    public static async Task<(byte[] Archive, DockerBuildContext Context)> CreateBytesAsync(
        string contextDirectory,
        string dockerfilePath,
        long maximumArchiveBytes,
        CancellationToken cancellationToken)
    {
        var archivePath = Path.Combine(Path.GetTempPath(), "citadel-build-contexts", $"{Guid.NewGuid():N}.tar");
        Directory.CreateDirectory(Path.GetDirectoryName(archivePath)!);

        try
        {
            var context = await CreateAsync(
                    contextDirectory,
                    dockerfilePath,
                    archivePath,
                    cancellationToken,
                    maximumArchiveBytes)
                .ConfigureAwait(false);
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

    private static async Task WriteFileEntryAsync(
        TarWriter writer,
        string filePath,
        string archiveName,
        CancellationToken cancellationToken)
    {
        var file = new FileInfo(filePath);
        if (file.LinkTarget is { Length: > 0 } linkTarget)
        {
            var linkEntry = new GnuTarEntry(TarEntryType.SymbolicLink, archiveName)
            {
                LinkName = linkTarget,
                ModificationTime = file.LastWriteTimeUtc
            };
            await writer.WriteEntryAsync(linkEntry, cancellationToken).ConfigureAwait(false);
            return;
        }

        await using var input = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 64 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var entry = new GnuTarEntry(TarEntryType.RegularFile, archiveName)
        {
            DataStream = input,
            ModificationTime = file.LastWriteTimeUtc
        };
        if (!OperatingSystem.IsWindows())
            entry.Mode = System.IO.File.GetUnixFileMode(filePath);

        await writer.WriteEntryAsync(entry, cancellationToken).ConfigureAwait(false);
    }

    private sealed class LimitedWriteStream(Stream inner, long maximumBytes) : Stream
    {
        private long written;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => written;
        public override long Position
        {
            get => written;
            set => throw new NotSupportedException();
        }

        public override void Flush() => inner.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken)
            => inner.FlushAsync(cancellationToken);

        public override void Write(byte[] buffer, int offset, int count)
        {
            Reserve(count);
            inner.Write(buffer, offset, count);
            written += count;
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            Reserve(buffer.Length);
            inner.Write(buffer);
            written += buffer.Length;
        }

        public override async ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            Reserve(buffer.Length);
            await inner.WriteAsync(buffer, cancellationToken);
            written += buffer.Length;
        }

        public override async Task WriteAsync(
            byte[] buffer,
            int offset,
            int count,
            CancellationToken cancellationToken)
        {
            Reserve(count);
            await inner.WriteAsync(buffer.AsMemory(offset, count), cancellationToken);
            written += count;
        }

        public override int Read(byte[] buffer, int offset, int count)
            => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin)
            => throw new NotSupportedException();

        public override void SetLength(long value)
            => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                inner.Flush();
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            await inner.FlushAsync();
            GC.SuppressFinalize(this);
        }

        private void Reserve(int count)
        {
            if (count < 0 || written > maximumBytes - count)
                throw new BuildContextSizeLimitExceededException(maximumBytes);
        }
    }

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

public sealed class BuildContextSizeLimitExceededException(long maximumBytes)
    : IOException($"Docker build context exceeds the maximum archive size of {maximumBytes} bytes.")
{
    public long MaximumBytes { get; } = maximumBytes;
}

internal sealed class DockerIgnoreMatcher
{
    private static readonly string[] AlwaysIgnoredDirectories = [".git"];
    private readonly IReadOnlyList<DockerIgnoreRule> rules;
    private readonly bool hasIncludeRules;

    private DockerIgnoreMatcher(IReadOnlyList<DockerIgnoreRule> rules)
    {
        this.rules = rules;
        hasIncludeRules = rules.Any(static rule => rule.Include);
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
            if (line.Length == 0)
                continue;

            if (line.StartsWith("\\#", StringComparison.Ordinal))
                line = line[1..];
            else if (line.StartsWith('#'))
                continue;

            var include = line.StartsWith('!') && !line.StartsWith("\\!", StringComparison.Ordinal);
            if (include)
                line = line[1..].Trim();
            else if (line.StartsWith("\\!", StringComparison.Ordinal))
                line = line[1..];

            if (line.Length == 0)
                continue;

            var rooted = line.StartsWith('/');
            var pattern = NormalizePattern(line);
            rules.Add(new DockerIgnoreRule(
                new System.Text.RegularExpressions.Regex(
                    ToRegexPattern(pattern, rooted || pattern.Contains('/')),
                    System.Text.RegularExpressions.RegexOptions.CultureInvariant,
                    TimeSpan.FromSeconds(1)),
                include));
        }

        return new DockerIgnoreMatcher(rules);
    }

    public bool IsIgnored(string relativePath)
    {
        var normalized = relativePath.TrimStart('/').Replace('\\', '/');
        if (IsAlwaysIgnored(normalized))
        {
            return true;
        }

        var ignored = false;
        foreach (var rule in rules)
        {
            if (rule.Regex.IsMatch(normalized))
                ignored = !rule.Include;
        }

        return ignored;
    }

    public bool ShouldTraverseDirectory(string relativePath)
    {
        var normalized = relativePath.TrimStart('/').Replace('\\', '/');
        if (IsAlwaysIgnored(normalized))
            return false;

        // With no negation rule, a directory that is ignored cannot contain anything that
        // will later be re-included, so avoid walking it. If negations exist, traversal is
        // conservative to preserve their ordered semantics.
        return !IsIgnored(normalized) || hasIncludeRules;
    }

    private static bool IsAlwaysIgnored(string normalizedPath)
        => AlwaysIgnoredDirectories.Any(dir =>
            normalizedPath.Equals(dir, StringComparison.Ordinal)
            || normalizedPath.StartsWith(dir + "/", StringComparison.Ordinal));

    private static string NormalizePattern(string pattern)
        => pattern.Trim()
            .Trim('/')
            .Replace('\\', '/');

    private static string ToRegexPattern(string pattern, bool rooted)
    {
        var builder = new StringBuilder();
        builder.Append(rooted ? "^" : "(?:^|.*/)");

        for (var index = 0; index < pattern.Length; index++)
        {
            var value = pattern[index];
            if (value == '*')
            {
                if (index + 1 < pattern.Length && pattern[index + 1] == '*')
                {
                    while (index + 1 < pattern.Length && pattern[index + 1] == '*')
                        index++;

                    if (index + 1 < pattern.Length && pattern[index + 1] == '/')
                    {
                        index++;
                        builder.Append("(?:.*/)?");
                    }
                    else
                    {
                        builder.Append(".*");
                    }
                }
                else
                {
                    builder.Append("[^/]*");
                }
                continue;
            }

            if (value == '?')
            {
                builder.Append("[^/]");
                continue;
            }

            if (value == '[')
            {
                var closing = pattern.IndexOf(']', index + 1);
                if (closing > index + 1)
                {
                    var characterClass = pattern[(index + 1)..closing];
                    if (characterClass.StartsWith('!'))
                        characterClass = "^" + characterClass[1..];
                    builder.Append('[').Append(characterClass).Append(']');
                    index = closing;
                    continue;
                }
            }

            builder.Append(System.Text.RegularExpressions.Regex.Escape(value.ToString()));
        }

        builder.Append("(?:/.*)?$");
        return builder.ToString();
    }

    private sealed record DockerIgnoreRule(
        System.Text.RegularExpressions.Regex Regex,
        bool Include);
}

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Default)]
[JsonSerializable(typeof(JSONMessage))]
[JsonSerializable(typeof(JSONProgress))]
[JsonSerializable(typeof(JSONError))]
[JsonSerializable(typeof(IReadOnlyDictionary<string, string>))]
internal partial class BuildImageJsonContext : JsonSerializerContext
{
}
