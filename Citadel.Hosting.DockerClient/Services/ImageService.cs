using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Hosting.Common.ErrorTypes;
using Hosting.DockerClient.Extensions;
using Hosting.DockerClient.HttpClient;
using Hosting.DockerClient.Mappers;
using Hosting.DockerClient.Models.Images;
using Hosting.DockerClient.Serializer;
using LightResults;
using Refit;

namespace Hosting.DockerClient.Services;

public interface IImageService
{
    Task<Result<IEnumerable<ImageSummary>>> ListAsync(CancellationToken cancellationToken);
    Task<Result<ImageInspect>> InspectAsync(string imageId, CancellationToken cancellationToken);
    Task<Result<DeleteImageResult>> DeleteAsync(DeleteImageCommand command, CancellationToken cancellationToken);

    IAsyncEnumerable<JSONMessage> StreamPullImage(PullImageStreamCommand command, CancellationToken cancellationToken);
}

internal class ImageService(IDockerClient dockerClient, IStreamService streamUtilService) : IImageService
{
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

    public async Task<Result<ImageInspect>> InspectAsync(string imageId, CancellationToken cancellationToken)
    {
        try
        {
            var response = await dockerClient.ImageInspect(imageId, null, cancellationToken: cancellationToken);
            return response;
        }
        catch (ApiException ex)
        {
            return ex.ToError<ImageInspect>();
        }
        catch (Exception ex)
        {
            return Result.Failure<ImageInspect>(ex.Message);
        }
    }

    public async IAsyncEnumerable<JSONMessage> StreamPullImage(PullImageStreamCommand command, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var stream = dockerClient.ImageCreate(command.FromImage, command.FromSrc, command.Repo, command.Tag, null, command.Changes, "", null, command.Auth, cancellationToken);
        await foreach (var message in streamUtilService.MonitorStreamForMessagesAsync<JSONMessage>(stream, PullImageJsonContext.Default.JSONMessage, cancellationToken))
        {
            yield return message;
        }
    }

}
