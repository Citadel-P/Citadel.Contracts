namespace Hosting.DockerClient.Models.Images;

public sealed record BuildImageStreamCommand(
    string ContextDirectory,
    string DockerfilePath,
    IReadOnlyList<string> Tags,
    IReadOnlyDictionary<string, string> BuildArgs,
    string? Target,
    string? RegistryAuth,
    string? RegistryHost,
    TimeSpan Timeout,
    int MaxLineBytes = 16_384,
    byte[]? ContextArchive = null,
    string? DockerfileArchivePath = null);

public sealed record PushImageStreamCommand(
    string ImageReference,
    string? RegistryAuth);
