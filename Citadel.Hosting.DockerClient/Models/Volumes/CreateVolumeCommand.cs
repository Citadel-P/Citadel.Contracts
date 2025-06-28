namespace Hosting.DockerClient.Models.Volumes;

public sealed record CreateVolumeCommand(string Name, string Driver, IDictionary<string, string> DriverOpts, IDictionary<string, string> Labels);
