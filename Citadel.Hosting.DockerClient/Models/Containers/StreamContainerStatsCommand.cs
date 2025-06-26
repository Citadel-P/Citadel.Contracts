namespace Hosting.DockerClient.Models.Containers;

public sealed record StreamContainerStatsCommand(int IntervalMs = 10_000);
