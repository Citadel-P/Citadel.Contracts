namespace Hosting.DockerClient.Models.Swarm;

public sealed record UpdateSwarmNodeCommand(
    string NodeId,
    long VersionIndex,
    string Availability,
    IReadOnlyDictionary<string, string> Labels);

public sealed record CreateSwarmSecretCommand(
    string Name,
    byte[] Data,
    IReadOnlyDictionary<string, string> Labels);

public sealed record UpdateSwarmSecretLabelsCommand(
    string SecretId,
    long VersionIndex,
    IReadOnlyDictionary<string, string> Labels);

public sealed record CreateSwarmConfigCommand(
    string Name,
    byte[] Data,
    IReadOnlyDictionary<string, string> Labels);

public sealed record SwarmResourceCreateResult(string ResourceId);

public sealed record UpdateSwarmConfigLabelsCommand(
    string ConfigId,
    long VersionIndex,
    IReadOnlyDictionary<string, string> Labels);
