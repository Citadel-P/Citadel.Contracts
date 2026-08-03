namespace Hosting.DockerClient.Models.Platforms;

public sealed record SwarmInfoResult(
    string NodeId,
    string NodeAddress,
    string LocalNodeState,
    bool ControlAvailable,
    string? Error,
    IEnumerable<SwarmPeerResult> RemoteManagers,
    long Nodes,
    long Managers,
    string? ClusterId = null,
    DateTimeOffset? ClusterCreatedAt = null,
    long? ServiceCount = null,
    long? RunningTaskCount = null);

public sealed record SwarmPeerResult(string NodeId, string Address);

public sealed record HealthCheckResult(bool Healthy);
