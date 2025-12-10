namespace Hosting.DockerClient.Models.Images;

public sealed record ExposedPortsResult(IEnumerable<string> Ports);
