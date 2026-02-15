using Hosting.Common;
using Hosting.Common.ErrorTypes;
using Hosting.DockerClient.Extensions;
using Hosting.DockerClient.HttpClient;
using Hosting.DockerClient.Mappers;
using Hosting.DockerClient.Models.Images;
using Hosting.DockerClient.Serializer;
using LightResults;
using Refit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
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

    IAsyncEnumerable<JSONMessage> StreamPullImage(PullImageStreamCommand command, CancellationToken cancellationToken);
}

internal class ImageService(IDockerClient dockerClient, IStreamService streamUtilService) : IImageService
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
                Labels: inspect.Config?.Labels ?? new Dictionary<string, string>()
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
