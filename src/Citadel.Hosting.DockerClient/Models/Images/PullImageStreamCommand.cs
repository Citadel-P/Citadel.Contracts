namespace Hosting.DockerClient.Models.Images;

public sealed record PullImageStreamCommand(
    string FromImage,
    string? FromSrc,
    string? Repo,
    string? Auth,
    string? Tag = null, IEnumerable<string>? Changes = null);