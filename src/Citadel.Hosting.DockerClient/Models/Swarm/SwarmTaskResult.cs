namespace Hosting.DockerClient.Models.Swarm;

public sealed record SwarmTaskResult(
    string Id,
    long VersionIndex,
    string Name,
    string ServiceId,
    int? Slot,
    string NodeId,
    string DesiredState,
    string State,
    string? StatusMessage,
    string? Error,
    string Image,
    IReadOnlyList<string> Ports,
    DateTimeOffset? StatusTimestamp,
    DateTimeOffset? CreatedAt,
    DateTimeOffset? UpdatedAt,
    string? ContainerId = null);
