namespace Hosting.DockerClient.Models.Volumes;

public sealed record ListVolumesCommand(bool? Dangling, string? Driver, string? Name);