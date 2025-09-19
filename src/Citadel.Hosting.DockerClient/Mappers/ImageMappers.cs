using Hosting.DockerClient.Models.Images;

namespace Hosting.DockerClient.Mappers;

internal static class ImageMappers
{
    internal static ImageResult Map(this ImageSummary image)
    {
        return new ImageResult(
            Id: image.Id,
            Size: image.Size,
            Containers: image.Containers,
            ParentId: image.ParentId,
            SharedSize: image.SharedSize,
            Created: image.Created,
            VirtualSize: image?.VirtualSize ?? 0,
            RepoTags: image.RepoTags?.ToList() ?? [],
            RepoDigests: image.RepoDigests?.ToList() ?? [],
            Labels: image.Labels?.ToDictionary() ?? []
        );
    }

    internal static DeleteImageResult Map(this ICollection<ImageDeleteResponseItem> response)
    {
        return new DeleteImageResult(response.Select(s => 
            new DeleteImageItemResult(
                new Dictionary<string, string>()
                {
                    ["Deleted"] = s.Deleted ?? string.Empty,
                    ["Untagged"] = s.Untagged ?? string.Empty
                }
            )
        ));
    }
}
