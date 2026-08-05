namespace Hosting.DockerClient.Models.Swarm;

public sealed record SwarmLogsResult(IReadOnlyList<string> Lines, bool Truncated);
