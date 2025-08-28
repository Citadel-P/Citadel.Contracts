namespace Hosting.DockerClient.Models.Images;

public sealed record RunImageInfoResult(
    IEnumerable<string> Volumes,
    IEnumerable<string> Networks,
    IEnumerable<string> ExposedPorts);
