namespace Hosting.DockerClient.Models.Stacks;

public sealed record StackApplyCommand(
    string PlatformAddress,
    string StackName,
    string? ComposeFileContent,
    string? ProjectName,
    string? EnvironmentFilePath,
    string? RegistryAuth,
    string? RegistryName,
    string? RegistryHost,
    bool DestroyBeforeDeploy,
    IReadOnlyList<string>? EnvironmentVariables,
    StackCommand? PreDeploy,
    StackCommand? PostDeploy,
    IReadOnlyList<string>? ServiceNames = null,
    bool PullImages = false,
    string? SourceWorkingDirectory = null,
    IReadOnlyList<string>? SourceComposeFilePaths = null,
    IReadOnlyList<string>? SourceEnvFilePaths = null,
    string? LabelsOverrideFilePath = null,
    string? GeneratedFilesDirectory = null,
    IReadOnlyList<StackSecretFile>? SecretFiles = null,
    IReadOnlyList<string>? SecretTargetServiceNames = null,
    StackOrchestrationMode OrchestrationMode = StackOrchestrationMode.DockerCompose,
    IReadOnlyList<StackSourceFile>? SourceFiles = null,
    IReadOnlyList<StackRetainedSwarmSecret>? RetainedSwarmSecrets = null,
    IReadOnlyList<StackRetainedSwarmConfig>? RetainedSwarmConfigs = null,
    bool ConvertComposeProjectToSwarm = false);

public enum StackOrchestrationMode
{
    DockerCompose = 0,
    DockerSwarm = 1
}

public sealed record StackSecretFile(
    string Name,
    string TargetPath,
    string Content);

public sealed record StackSourceFile(
    string RelativePath,
    byte[] Content);

public sealed record StackRetainedSwarmSecret(
    string ComposeResourceName,
    string DockerResourceName,
    IReadOnlyList<StackRetainedSwarmSecretMount> Mounts);

public sealed record StackRetainedSwarmSecretMount(string ServiceName, string TargetName);

public sealed record StackRetainedSwarmConfig(
    string ComposeResourceName,
    string DockerResourceName,
    IReadOnlyList<StackRetainedSwarmConfigMount> Mounts);

public sealed record StackRetainedSwarmConfigMount(string ServiceName, string TargetName);

public abstract record StackSpec(
    string? ProjectName,
    StackCommand? PreDeploy,
    StackCommand? PostDeploy,
    List<string>? EnvVars = null,
    string? EnvFilePath = null,
    Guid? RegistryId = null
    );

public record StackCommand(List<string> Commands, string Path = "./");
