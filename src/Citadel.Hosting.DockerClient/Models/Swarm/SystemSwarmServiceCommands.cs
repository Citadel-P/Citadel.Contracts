namespace Hosting.DockerClient.Models.Swarm;

public sealed record SystemSwarmServiceSpec(
    string Image,
    IReadOnlyList<string> Environment,
    string ManagerNodeId,
    string StateVolumeName,
    string BootstrapSecretId,
    string BootstrapSecretName,
    string? CaConfigId,
    string? CaConfigName,
    long LimitNanoCpus,
    long LimitMemoryBytes,
    long PidsLimit,
    long StopGracePeriodNanoseconds,
    IReadOnlyList<string> SupportedArchitectures);

public sealed record CreateSystemSwarmServiceCommand(
    Guid OperationId,
    string DockerName,
    SystemSwarmServiceSpec Spec,
    IReadOnlyDictionary<string, string> Labels,
    IReadOnlyDictionary<string, string> ContainerLabels);

public sealed record UpdateSystemSwarmServiceCommand(
    Guid OperationId,
    string ServiceId,
    long VersionIndex,
    SystemSwarmServiceSpec Spec,
    IReadOnlyDictionary<string, string> Labels,
    IReadOnlyDictionary<string, string> ContainerLabels);
