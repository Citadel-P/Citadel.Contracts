namespace Hosting.DockerClient.Models.Volumes;

public sealed record ListVolumesResult(ICollection<VolumeResult> Volumes);
