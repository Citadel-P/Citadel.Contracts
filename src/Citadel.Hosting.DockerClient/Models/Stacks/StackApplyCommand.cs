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
    IReadOnlyList<string>? SecretTargetServiceNames = null);

public sealed record StackSecretFile(
    string Name,
    string TargetPath,
    string Content);

public abstract record StackSpec(
    string? ProjectName,
    StackCommand? PreDeploy,
    StackCommand? PostDeploy,
    List<string>? EnvVars = null,
    string? EnvFilePath = null,
    Guid? RegistryId = null
    );

public record StackCommand(List<string> Commands, string Path = "./");
