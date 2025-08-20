namespace Hosting.DockerClient.Models.Images;

public sealed record DeleteImageResult(IEnumerable<DeleteImageItemResult> Items);

public sealed record DeleteImageItemResult(IReadOnlyDictionary<string, string> Result);
