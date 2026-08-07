namespace Hosting.DockerClient.Models.Swarm;

public sealed record SwarmServiceMutationSpec(
    string Image,
    string SchedulingMode,
    int? Replicas,
    IReadOnlyList<string> Command,
    IReadOnlyList<string> Arguments,
    IReadOnlyList<string> Environment,
    string? User,
    string? WorkingDirectory,
    SwarmHealthCheckSpec? HealthCheck,
    long? StopGracePeriodNanoseconds,
    IReadOnlyList<SwarmPortSpec> Ports,
    IReadOnlyList<string> NetworkIds,
    IReadOnlyList<SwarmMountSpec> Mounts,
    IReadOnlyList<SwarmSecretReferenceSpec> Secrets,
    IReadOnlyList<SwarmConfigReferenceSpec> Configs,
    SwarmResourceSpec? Resources,
    IReadOnlyList<string> PlacementConstraints,
    SwarmRestartPolicySpec? RestartPolicy,
    SwarmUpdatePolicySpec? UpdatePolicy,
    int ForceUpdate = 0);

public sealed record SwarmHealthCheckSpec(
    IReadOnlyList<string> Test,
    long? IntervalNanoseconds,
    long? TimeoutNanoseconds,
    int? Retries,
    long? StartPeriodNanoseconds);

public sealed record SwarmPortSpec(int TargetPort, int? PublishedPort, string Protocol, string PublishMode);
public sealed record SwarmMountSpec(string Kind, string Source, string Target, bool ReadOnly);
public sealed record SwarmSecretReferenceSpec(string Id, string Name, string TargetName);
public sealed record SwarmConfigReferenceSpec(string Id, string Name, string TargetName);
public sealed record SwarmResourceSpec(long? LimitNanoCpus, long? LimitMemoryBytes, long? ReservationNanoCpus, long? ReservationMemoryBytes);
public sealed record SwarmRestartPolicySpec(string Condition, long? DelayNanoseconds, int? MaximumAttempts, long? WindowNanoseconds);
public sealed record SwarmUpdatePolicySpec(int Parallelism, long? DelayNanoseconds, string Order, string FailureAction);

public sealed record CreateSwarmServiceCommand(
    Guid OperationId,
    string DockerName,
    SwarmServiceMutationSpec Spec,
    IReadOnlyDictionary<string, string> Labels,
    string? RegistryAuth);

public sealed record UpdateSwarmServiceCommand(
    Guid OperationId,
    string ServiceId,
    long VersionIndex,
    SwarmServiceMutationSpec Spec,
    IReadOnlyDictionary<string, string> Labels,
    string? RegistryAuth);

public sealed record DeleteSwarmServiceCommand(Guid OperationId, string ServiceId);

public sealed record SwarmServiceMutationResult(
    string? ServiceId,
    IReadOnlyList<string> Warnings);
