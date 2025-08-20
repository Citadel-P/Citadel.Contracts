using Hosting.DockerClient.HttpClient;
using Hosting.DockerClient.Models.Images;

namespace Hosting.DockerClient.Mappers;

internal static class ImageMappers
{
    public static DeleteImageResult Map(this ICollection<ImageDeleteResponseItem> response)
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
