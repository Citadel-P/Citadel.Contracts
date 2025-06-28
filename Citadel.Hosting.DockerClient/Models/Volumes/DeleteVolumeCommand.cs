namespace Hosting.DockerClient.Models.Volumes;

public sealed record DeleteVolumeCommand(string[] Names, bool Force);
