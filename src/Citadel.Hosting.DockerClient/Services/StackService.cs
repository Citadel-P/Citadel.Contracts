using Hosting.Common;
using Hosting.DockerClient.Models.Stacks;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Hosting.DockerClient.Services;

public interface IStackService
{
    IAsyncEnumerable<StackApplyResult> ApplyStreamAsync(StackApplyCommand applyCommand, CancellationToken cancellationToken = default);
}

internal class StackService : IStackService
{
    private const string DockerExecutable = "docker";
    private const string ComposeFileName = "compose.yml";
    private const string DockerConfigDirectory = "docker-config";
    private const string SecretsDirectory = "secrets";
    private const string SecretMountsOverridePattern = "citadel.secrets*.yml";
    private const int MaxTransportSourceFiles = 512;
    private const long MaxTransportSourceBytes = 12L * 1024 * 1024;
    private static readonly TimeSpan ComposeStatusSettleDelay = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan SwarmDeployTimeout = TimeSpan.FromMinutes(5);

    private readonly ICommandExecutor commandExecutor;
    private readonly Func<TimeSpan, CancellationToken, ValueTask> delayAsync;
    private readonly string stacksDirectory;

    public StackService(ICommandExecutor commandExecutor)
        : this(
            commandExecutor,
            static async (delay, cancellationToken) => await Task.Delay(delay, cancellationToken),
            Constants.StacksDir)
    {
    }

    internal StackService(
        ICommandExecutor commandExecutor,
        Func<TimeSpan, CancellationToken, ValueTask> delayAsync,
        string stacksDirectory)
    {
        this.commandExecutor = commandExecutor;
        this.delayAsync = delayAsync;
        this.stacksDirectory = stacksDirectory;
    }

    public async IAsyncEnumerable<StackApplyResult> ApplyStreamAsync(StackApplyCommand applyCommand, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var stagedSource = await StageTransportSourceAsync(applyCommand, cancellationToken);
        if (stagedSource.ErrorMessage is not null)
        {
            yield return StackApplyResult.StdErr(stagedSource.ErrorMessage);
            yield return StackApplyResult.Finished(1);
            yield break;
        }

        var stagedSourceRoot = stagedSource.RootPath;
        string? transientRunRoot = null;
        try
        {
            var hasStagedSource = !string.IsNullOrWhiteSpace(stagedSourceRoot);
            var isSwarmApply = applyCommand.OrchestrationMode == StackOrchestrationMode.DockerSwarm;
            var isSourceBackedApply = !string.IsNullOrWhiteSpace(applyCommand.SourceWorkingDirectory)
                && applyCommand.SourceComposeFilePaths is { Count: > 0 };

            if (isSwarmApply && !hasStagedSource && !isSourceBackedApply)
                transientRunRoot = Path.Combine(stacksDirectory, "runs", Guid.NewGuid().ToString("N"));

            var workingDirectory = isSourceBackedApply
                ? ResolveSourcePath(stagedSourceRoot, applyCommand.SourceWorkingDirectory!)
                : Path.GetFullPath(
                    transientRunRoot
                    ?? applyCommand.GeneratedFilesDirectory
                    ?? Path.Combine(stacksDirectory, SanitizeSegment(applyCommand.StackName)));
            Directory.CreateDirectory(workingDirectory);
            if (transientRunRoot is not null)
                TryRestrictDirectoryPermissions(transientRunRoot);

            var encodingWithoutBOM = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            var generatedFilesDirectory = isSourceBackedApply
                ? hasStagedSource
                    ? ResolveSourcePath(stagedSourceRoot, applyCommand.GeneratedFilesDirectory ?? ".citadel")
                    : Path.GetFullPath(applyCommand.GeneratedFilesDirectory ?? Path.Combine(workingDirectory, ".citadel"))
                : workingDirectory;
            Directory.CreateDirectory(generatedFilesDirectory);

            string? generatedComposeFilePath = null;
            List<string> composeFilePaths;
            if (isSourceBackedApply)
            {
                var sourceComposeFilePaths = applyCommand.SourceComposeFilePaths!
                    .Where(path => !string.IsNullOrWhiteSpace(path))
                    .Select(path => ResolveSourcePath(stagedSourceRoot, path))
                    .ToList();

                if (!string.IsNullOrWhiteSpace(applyCommand.LabelsOverrideFilePath))
                {
                    sourceComposeFilePaths.Add(ResolveSourcePath(stagedSourceRoot, applyCommand.LabelsOverrideFilePath));
                }

                composeFilePaths = sourceComposeFilePaths;
            }
            else
            {
                if (string.IsNullOrWhiteSpace(applyCommand.ComposeFileContent))
                {
                    yield return StackApplyResult.StdErr("Compose file content is required.");
                    yield break;
                }

                var composeFilePath = Path.Combine(workingDirectory, ComposeFileName);
                generatedComposeFilePath = composeFilePath;
                await System.IO.File.WriteAllTextAsync(
                    composeFilePath,
                    applyCommand.ComposeFileContent,
                    encodingWithoutBOM,
                    cancellationToken);

                composeFilePaths = [composeFilePath];
            }

            var envFilePaths = isSourceBackedApply
                ? applyCommand.SourceEnvFilePaths?
                    .Where(path => !string.IsNullOrWhiteSpace(path))
                    .Select(path => ResolveSourcePath(stagedSourceRoot, path))
                    .ToList() ?? new List<string>()
                : new List<string>();

            string? generatedEnvFilePath = null;
            if (applyCommand.EnvironmentVariables is { Count: > 0 })
            {
                generatedEnvFilePath = Path.Combine(
                    generatedFilesDirectory,
                    string.IsNullOrWhiteSpace(applyCommand.EnvironmentFilePath)
                        ? ".env"
                        : applyCommand.EnvironmentFilePath);

                var envDir = Path.GetDirectoryName(generatedEnvFilePath);

                if (!string.IsNullOrWhiteSpace(envDir))
                {
                    Directory.CreateDirectory(envDir);
                }

                await System.IO.File.WriteAllLinesAsync(
                    generatedEnvFilePath,
                    applyCommand.EnvironmentVariables,
                    encodingWithoutBOM,
                    cancellationToken);

                envFilePaths.Add(generatedEnvFilePath);
            }

            MountedSecretFiles? mountedSecretFiles = null;
            string? retainedSwarmSecretsOverridePath = null;
            string? retainedSwarmConfigsOverridePath = null;
            if (applyCommand.RetainedSwarmSecrets is { Count: > 0 })
            {
                if (!isSwarmApply)
                    throw new InvalidOperationException("Retained Swarm Secrets can only be used by Docker Swarm Stacks.");

                retainedSwarmSecretsOverridePath = Path.Combine(
                    generatedFilesDirectory,
                    "citadel.secrets.retained.yml");
                await System.IO.File.WriteAllTextAsync(
                    retainedSwarmSecretsOverridePath,
                    BuildRetainedSwarmSecretsOverride(applyCommand.RetainedSwarmSecrets),
                    encodingWithoutBOM,
                    cancellationToken);
                composeFilePaths.Add(retainedSwarmSecretsOverridePath);
            }
            else if (applyCommand.SecretFiles is { Count: > 0 })
            {
                mountedSecretFiles = await GenerateMountedSecretsAsync(
                    generatedFilesDirectory,
                    applyCommand.SecretFiles,
                    applyCommand.SecretTargetServiceNames ?? [],
                    encodingWithoutBOM,
                    isSwarmApply,
                    cancellationToken);

                composeFilePaths.Add(mountedSecretFiles.OverrideFilePath);
            }

            if (applyCommand.RetainedSwarmConfigs is { Count: > 0 })
            {
                if (!isSwarmApply)
                    throw new InvalidOperationException("Retained Swarm Configs can only be used by Docker Swarm Stacks.");

                retainedSwarmConfigsOverridePath = Path.Combine(
                    generatedFilesDirectory,
                    "citadel.configs.retained.yml");
                await System.IO.File.WriteAllTextAsync(
                    retainedSwarmConfigsOverridePath,
                    BuildRetainedSwarmConfigsOverride(applyCommand.RetainedSwarmConfigs),
                    encodingWithoutBOM,
                    cancellationToken);
                composeFilePaths.Add(retainedSwarmConfigsOverridePath);
            }

            string? dockerConfigDirectory = null;
            var hasMountedSecrets = applyCommand.SecretFiles is { Count: > 0 };
            var applySucceeded = false;
            try
            {
                var processEnvironment = isSwarmApply
                    ? await BuildSwarmProcessEnvironmentAsync(
                        envFilePaths,
                        applyCommand.EnvironmentVariables,
                        cancellationToken)
                    : BuildProcessEnvironment(applyCommand.EnvironmentVariables);

                var isServiceScopedApply = applyCommand.ServiceNames is { Count: > 0 };
                var composeInvocation = new ComposeInvocation(composeFilePaths, envFilePaths, applyCommand.ProjectName, workingDirectory);

                if (applyCommand.ConvertComposeProjectToSwarm && !isSwarmApply)
                {
                    yield return StackApplyResult.StdErr("Compose project conversion requires Docker Swarm orchestration.");
                    yield return StackApplyResult.Finished(1);
                    yield break;
                }

                if (isSwarmApply && (isServiceScopedApply
                    || applyCommand.DestroyBeforeDeploy
                    || applyCommand.PreDeploy is not null
                    || applyCommand.PostDeploy is not null))
                {
                    yield return StackApplyResult.StdErr(
                        "Swarm Stack deploy does not support service-scoped apply, destroy-before-deploy, or pre/post commands.");
                    yield return StackApplyResult.Finished(1);
                    yield break;
                }

                if (applyCommand.DestroyBeforeDeploy && !isServiceScopedApply)
                {
                    yield return StackApplyResult.SystemMessage("Cleaning up before deploy...");

                    await foreach (var result in RunDockerComposeDownAsync(
                        composeInvocation,
                        workingDirectory,
                        processEnvironment,
                        cancellationToken))
                    {
                        yield return result;

                        if (result.Type == StackApplyEventType.CommandCompleted)
                        {
                            if (result.ExitCode != 0)
                            {
                                yield break;
                            }
                        }
                    }
                }

                if (applyCommand.ConvertComposeProjectToSwarm)
                {
                    yield return StackApplyResult.SystemMessage(
                        "Stopping the existing Docker Compose project without deleting its volumes...");
                    int? composeDownExitCode = null;
                    await foreach (var result in RunDockerComposeDownAsync(
                        composeInvocation,
                        workingDirectory,
                        processEnvironment,
                        cancellationToken))
                    {
                        if (result.Type == StackApplyEventType.CommandCompleted)
                            composeDownExitCode = result.ExitCode;
                        else
                            yield return result;
                    }

                    if (composeDownExitCode != 0)
                    {
                        yield return StackApplyResult.StdErr(
                            "The Compose project could not be stopped, so Swarm conversion was not attempted.");
                        yield return StackApplyResult.SystemMessage(
                            "Restoring the Docker Compose project after the incomplete shutdown...");
                        int? restoreExitCode = null;
                        await foreach (var result in RunDockerComposeUpAsync(
                            composeInvocation,
                            null,
                            false,
                            workingDirectory,
                            processEnvironment,
                            dockerConfigDirectory,
                            cancellationToken))
                        {
                            if (result.Type == StackApplyEventType.CommandCompleted)
                                restoreExitCode = result.ExitCode;
                            else
                                yield return result;
                        }

                        if (restoreExitCode == 0)
                        {
                            yield return StackApplyResult.SystemMessage(
                                "The Docker Compose project was restored.");
                        }
                        else
                        {
                            yield return StackApplyResult.StdErr(
                                $"Automatic Compose restore failed with exit code {restoreExitCode?.ToString() ?? "unknown"}.");
                        }

                        yield return StackApplyResult.Finished(composeDownExitCode ?? 1);
                        yield break;
                    }
                }

                if (applyCommand.PreDeploy is not null)
                {
                    yield return StackApplyResult.SystemMessage("Running pre-deploy commands...");

                    await foreach (var result in RunStackCommandAsync(
                        applyCommand.PreDeploy,
                        workingDirectory,
                        processEnvironment,
                        cancellationToken))
                    {
                        yield return result;

                        if (result.Type == StackApplyEventType.CommandCompleted && result.ExitCode != 0)
                        {
                            yield break;
                        }
                    }
                }

                if (applyCommand.RegistryAuth is not null || isSwarmApply)
                {
                    dockerConfigDirectory = Path.Combine(generatedFilesDirectory, DockerConfigDirectory);
                    Directory.CreateDirectory(dockerConfigDirectory);

                    if (applyCommand.RegistryAuth is not null)
                    {
                        yield return StackApplyResult.SystemMessage($"Setting up registry config for: {applyCommand.RegistryName}...");

                        await System.IO.File.WriteAllTextAsync(
                            Path.Combine(dockerConfigDirectory, "config.json"),
                            BuildDockerConfig(applyCommand.RegistryAuth, applyCommand.RegistryHost ?? "https://index.docker.io/v1/"),
                            encodingWithoutBOM,
                            cancellationToken);
                    }
                }

                if (isSwarmApply)
                {
                    yield return StackApplyResult.SystemMessage("Submitting Stack deployment to Docker Swarm...");
                    int? deployExitCode = null;
                    await foreach (var result in RunDockerStackDeployAsync(
                        composeFilePaths,
                        applyCommand.ProjectName ?? applyCommand.StackName,
                        applyCommand.PullImages,
                        applyCommand.RegistryAuth is not null,
                        workingDirectory,
                        processEnvironment,
                        dockerConfigDirectory!,
                        cancellationToken))
                    {
                        if (applyCommand.ConvertComposeProjectToSwarm
                            && result.Type == StackApplyEventType.CommandCompleted)
                        {
                            deployExitCode = result.ExitCode;
                        }
                        else
                        {
                            yield return result;
                            if (result.Type == StackApplyEventType.CommandCompleted && result.ExitCode != 0)
                                yield break;
                        }
                    }

                    if (applyCommand.ConvertComposeProjectToSwarm)
                    {
                        if (deployExitCode != 0)
                        {
                            yield return StackApplyResult.SystemMessage(
                                "Swarm deployment was rejected. Restoring the Docker Compose project...");
                            int? restoreExitCode = null;
                            await foreach (var result in RunDockerComposeUpAsync(
                                composeInvocation,
                                null,
                                false,
                                workingDirectory,
                                processEnvironment,
                                dockerConfigDirectory,
                                cancellationToken))
                            {
                                if (result.Type == StackApplyEventType.CommandCompleted)
                                    restoreExitCode = result.ExitCode;
                                else
                                    yield return result;
                            }

                            if (restoreExitCode == 0)
                            {
                                yield return StackApplyResult.SystemMessage(
                                    "The original Docker Compose project was restored.");
                            }
                            else
                            {
                                yield return StackApplyResult.StdErr(
                                    $"Automatic Compose restore failed with exit code {restoreExitCode?.ToString() ?? "unknown"}.");
                            }

                            yield return StackApplyResult.Finished(deployExitCode ?? 1);
                            yield break;
                        }

                        yield return StackApplyResult.Finished(0);
                    }

                    applySucceeded = true;
                    yield break;
                }

                await foreach (var result in RunDockerComposeUpAsync(
                    composeInvocation,
                    applyCommand.ServiceNames,
                    applyCommand.PullImages,
                    workingDirectory,
                    processEnvironment,
                    dockerConfigDirectory,
                    cancellationToken))
                {
                    yield return result;

                    if (result.Type == StackApplyEventType.CommandCompleted)
                    {
                        if (result.ExitCode != 0)
                        {
                            yield break;
                        }
                    }
                }

                if (applyCommand.PostDeploy is not null)
                {
                    yield return StackApplyResult.SystemMessage("Running post-deploy commands...");
                    await foreach (var result in RunStackCommandAsync(
                        applyCommand.PostDeploy,
                        workingDirectory,
                        processEnvironment,
                        cancellationToken))
                    {
                        yield return result;

                        if (result.Type == StackApplyEventType.CommandCompleted && result.ExitCode != 0)
                        {
                            yield break;
                        }
                    }
                }

                var composeStatus = await InspectComposeStatusAsync(
                    composeInvocation,
                    workingDirectory,
                    processEnvironment,
                    cancellationToken);
                if (composeStatus.Status is not null)
                {
                    yield return StackApplyResult.ComposeStatus(composeStatus.Status);
                }

                applySucceeded = true;
            }
            finally
            {
                DeleteGeneratedEnvFile(generatedEnvFilePath);
                DeleteGeneratedDockerConfigDirectory(dockerConfigDirectory);
                if (isSwarmApply)
                    DeleteGeneratedComposeFile(generatedComposeFilePath);
                DeleteGeneratedComposeFile(retainedSwarmSecretsOverridePath);
                DeleteGeneratedComposeFile(retainedSwarmConfigsOverridePath);
                if (isSwarmApply || (applySucceeded && !hasMountedSecrets))
                {
                    DeleteMountedSecretFiles(generatedFilesDirectory);
                }
                else if (applySucceeded && mountedSecretFiles is not null)
                {
                    PruneMountedSecretFiles(generatedFilesDirectory, mountedSecretFiles);
                }
                else if (mountedSecretFiles is not null)
                {
                    DeleteMountedSecretVersion(mountedSecretFiles);
                }
            }
        }
        finally
        {
            DeleteStagedSourceDirectory(stagedSourceRoot);
            DeleteStagedSourceDirectory(transientRunRoot);
        }
    }

    private async Task<StagedSourceResult> StageTransportSourceAsync(
        StackApplyCommand command,
        CancellationToken cancellationToken)
    {
        CleanupStaleRunDirectories();

        if (command.SourceFiles is not { Count: > 0 })
            return StagedSourceResult.Empty;

        if (command.SourceFiles.Count > MaxTransportSourceFiles)
            return StagedSourceResult.Failure($"Stack source contains more than {MaxTransportSourceFiles} files.");

        var totalBytes = command.SourceFiles.Sum(static file => (long)file.Content.Length);
        if (totalBytes > MaxTransportSourceBytes)
            return StagedSourceResult.Failure($"Stack source exceeds the {MaxTransportSourceBytes / (1024 * 1024)} MiB transport limit.");

        var root = Path.Combine(stacksDirectory, "runs", Guid.NewGuid().ToString("N"));
        string? error = null;
        try
        {
            Directory.CreateDirectory(root);
            TryRestrictDirectoryPermissions(root);

            foreach (var sourceFile in command.SourceFiles)
            {
                var targetPath = ResolveSourcePath(root, sourceFile.RelativePath);
                var parent = Path.GetDirectoryName(targetPath);
                if (!string.IsNullOrWhiteSpace(parent))
                    Directory.CreateDirectory(parent);

                await System.IO.File.WriteAllBytesAsync(targetPath, sourceFile.Content, cancellationToken);
                TryRestrictFilePermissions(targetPath);
            }

            ValidateTransportPath(root, command.SourceWorkingDirectory, "source working directory");
            foreach (var path in command.SourceComposeFilePaths ?? [])
                ValidateTransportPath(root, path, "Compose file");
            foreach (var path in command.SourceEnvFilePaths ?? [])
                ValidateTransportPath(root, path, "environment file");
            ValidateTransportPath(root, command.LabelsOverrideFilePath, "labels override file", required: false);
            ValidateTransportPath(root, command.GeneratedFilesDirectory, "generated files directory", required: false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            DeleteStagedSourceDirectory(root);
            throw;
        }
        catch (Exception ex)
        {
            error = $"Unable to stage Stack source: {ex.Message}";
        }

        if (error is null)
            return StagedSourceResult.Success(root);

        DeleteStagedSourceDirectory(root);
        return StagedSourceResult.Failure(error);
    }

    private static void ValidateTransportPath(
        string root,
        string? path,
        string description,
        bool required = true)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            if (required)
                throw new InvalidDataException($"The {description} is required.");
            return;
        }

        _ = ResolveSourcePath(root, path);
    }

    private static string ResolveSourcePath(string? stagedSourceRoot, string path)
    {
        if (string.IsNullOrWhiteSpace(stagedSourceRoot))
            return Path.GetFullPath(path);
        if (Path.IsPathRooted(path))
            throw new InvalidDataException("Transported Stack source paths must be relative.");

        var root = Path.GetFullPath(stagedSourceRoot);
        var resolved = Path.GetFullPath(Path.Combine(root, path));
        var rootPrefix = root.EndsWith(Path.DirectorySeparatorChar)
            ? root
            : root + Path.DirectorySeparatorChar;
        if (!resolved.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Transported Stack source path escapes the run directory.");

        return resolved;
    }

    private static void DeleteStagedSourceDirectory(string? stagedSourceRoot)
    {
        if (string.IsNullOrWhiteSpace(stagedSourceRoot) || !Directory.Exists(stagedSourceRoot))
            return;

        try
        {
            Directory.Delete(stagedSourceRoot, recursive: true);
        }
        catch
        {
            // A later Stack run removes stale Citadel-owned run directories.
        }
    }

    private void CleanupStaleRunDirectories()
    {
        var runsRoot = Path.Combine(stacksDirectory, "runs");
        if (!Directory.Exists(runsRoot))
            return;

        var cutoff = DateTime.UtcNow.Subtract(TimeSpan.FromMinutes(30));
        try
        {
            foreach (var directory in Directory.EnumerateDirectories(runsRoot))
            {
                if (!Guid.TryParseExact(Path.GetFileName(directory), "N", out _)
                    || Directory.GetLastWriteTimeUtc(directory) >= cutoff)
                {
                    continue;
                }

                DeleteStagedSourceDirectory(directory);
            }
        }
        catch
        {
            // Cleanup is best effort and must not prevent the next deployment.
        }
    }

    private static void DeleteGeneratedComposeFile(string? generatedComposeFilePath)
    {
        if (!string.IsNullOrWhiteSpace(generatedComposeFilePath) && System.IO.File.Exists(generatedComposeFilePath))
            System.IO.File.Delete(generatedComposeFilePath);
    }

    private static void DeleteGeneratedEnvFile(string? generatedEnvFilePath)
    {
        if (string.IsNullOrWhiteSpace(generatedEnvFilePath) || !System.IO.File.Exists(generatedEnvFilePath))
            return;

        System.IO.File.Delete(generatedEnvFilePath);
    }

    private static void DeleteGeneratedDockerConfigDirectory(string? dockerConfigDirectory)
    {
        if (string.IsNullOrWhiteSpace(dockerConfigDirectory) || !Directory.Exists(dockerConfigDirectory))
            return;

        Directory.Delete(dockerConfigDirectory, recursive: true);
    }

    private static void DeleteMountedSecretFiles(string generatedFilesDirectory)
    {
        var secretsDirectory = Path.Combine(generatedFilesDirectory, SecretsDirectory);
        if (Directory.Exists(secretsDirectory))
        {
            Directory.Delete(secretsDirectory, recursive: true);
        }

        DeleteSecretOverrideFiles(generatedFilesDirectory, retainedOverrideFilePath: null);
    }

    private static async Task<MountedSecretFiles> GenerateMountedSecretsAsync(
        string generatedFilesDirectory,
        IReadOnlyList<StackSecretFile> secretFiles,
        IReadOnlyList<string> serviceNames,
        Encoding encoding,
        bool useSwarmSecrets,
        CancellationToken cancellationToken)
    {
        var targetServiceNames = serviceNames
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (targetServiceNames.Length == 0)
            throw new InvalidOperationException("Mounted file secrets require at least one Compose service.");

        var version = ComputeMountedSecretVersion(secretFiles);
        var secretsRoot = Path.Combine(generatedFilesDirectory, SecretsDirectory);
        var secretsDirectory = Path.Combine(secretsRoot, version);
        Directory.CreateDirectory(secretsRoot);
        Directory.CreateDirectory(secretsDirectory);

        var sourceBySecret = new List<(StackSecretFile Secret, string SourcePath)>(secretFiles.Count);
        foreach (var secret in secretFiles)
        {
            var sourcePath = Path.Combine(secretsDirectory, SanitizeSegment(secret.Name));
            await System.IO.File.WriteAllTextAsync(sourcePath, secret.Content, encoding, cancellationToken);
            TryRestrictFilePermissions(sourcePath);
            sourceBySecret.Add((secret, sourcePath));
        }

        var overridePath = Path.Combine(generatedFilesDirectory, $"citadel.secrets.{version}.yml");
        await System.IO.File.WriteAllTextAsync(
            overridePath,
            useSwarmSecrets
                ? BuildSwarmSecretMountsOverride(targetServiceNames, sourceBySecret, version)
                : BuildSecretMountsOverride(targetServiceNames, sourceBySecret),
            encoding,
            cancellationToken);

        return new MountedSecretFiles(secretsDirectory, overridePath);
    }

    private static void PruneMountedSecretFiles(string generatedFilesDirectory, MountedSecretFiles retainedFiles)
    {
        var secretsRoot = Path.Combine(generatedFilesDirectory, SecretsDirectory);
        if (Directory.Exists(secretsRoot))
        {
            foreach (var file in Directory.EnumerateFiles(secretsRoot))
            {
                System.IO.File.Delete(file);
            }

            foreach (var directory in Directory.EnumerateDirectories(secretsRoot))
            {
                if (!string.Equals(Path.GetFullPath(directory), Path.GetFullPath(retainedFiles.SecretsDirectory), StringComparison.OrdinalIgnoreCase))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
        }

        DeleteSecretOverrideFiles(generatedFilesDirectory, retainedFiles.OverrideFilePath);
    }

    private static void DeleteMountedSecretVersion(MountedSecretFiles generatedFiles)
    {
        if (Directory.Exists(generatedFiles.SecretsDirectory))
            Directory.Delete(generatedFiles.SecretsDirectory, recursive: true);
        if (System.IO.File.Exists(generatedFiles.OverrideFilePath))
            System.IO.File.Delete(generatedFiles.OverrideFilePath);
    }

    private static void DeleteSecretOverrideFiles(string generatedFilesDirectory, string? retainedOverrideFilePath)
    {
        var retained = string.IsNullOrWhiteSpace(retainedOverrideFilePath)
            ? null
            : Path.GetFullPath(retainedOverrideFilePath);

        foreach (var overrideFile in Directory.EnumerateFiles(generatedFilesDirectory, SecretMountsOverridePattern))
        {
            if (retained is not null && string.Equals(Path.GetFullPath(overrideFile), retained, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            System.IO.File.Delete(overrideFile);
        }
    }

    private static string ComputeMountedSecretVersion(IReadOnlyList<StackSecretFile> secretFiles)
    {
        using var hash = SHA256.Create();
        foreach (var secret in secretFiles
            .OrderBy(secret => secret.Name, StringComparer.Ordinal)
            .ThenBy(secret => secret.TargetPath, StringComparer.Ordinal))
        {
            AppendHashPart(hash, secret.Name);
            AppendHashPart(hash, secret.TargetPath);
            AppendHashPart(hash, secret.Content);
        }

        hash.TransformFinalBlock([], 0, 0);
        return Convert.ToHexString(hash.Hash!)[..16].ToLowerInvariant();
    }

    private static void AppendHashPart(HashAlgorithm hash, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        var length = BitConverter.GetBytes(bytes.Length);
        hash.TransformBlock(length, 0, length.Length, null, 0);
        hash.TransformBlock(bytes, 0, bytes.Length, null, 0);
    }

    private static string BuildSecretMountsOverride(
        IReadOnlyList<string> serviceNames,
        IReadOnlyList<(StackSecretFile Secret, string SourcePath)> secrets)
    {
        var builder = new StringBuilder();
        builder.AppendLine("services:");
        foreach (var serviceName in serviceNames)
        {
            builder.Append("  ").Append(QuoteYaml(serviceName)).AppendLine(":");
            builder.AppendLine("    volumes:");
            foreach (var (secret, sourcePath) in secrets)
            {
                builder.AppendLine("      - type: bind");
                builder.Append("        source: ").AppendLine(QuoteYaml(sourcePath));
                builder.Append("        target: ").AppendLine(QuoteYaml(secret.TargetPath));
                builder.AppendLine("        read_only: true");
            }
        }

        return builder.ToString();
    }

    private static string BuildSwarmSecretMountsOverride(
        IReadOnlyList<string> serviceNames,
        IReadOnlyList<(StackSecretFile Secret, string SourcePath)> secrets,
        string version)
    {
        var resources = secrets.Select(item => (
            item.Secret,
            item.SourcePath,
            Key: $"citadel-{NormalizeSwarmSecretKey(item.Secret.Name)}-{version}"))
            .ToArray();
        var builder = new StringBuilder();
        builder.AppendLine("services:");
        foreach (var serviceName in serviceNames)
        {
            builder.Append("  ").Append(QuoteYaml(serviceName)).AppendLine(":");
            builder.AppendLine("    secrets:");
            foreach (var resource in resources)
            {
                builder.Append("      - source: ").AppendLine(QuoteYaml(resource.Key));
                builder.Append("        target: ").AppendLine(QuoteYaml(Path.GetFileName(resource.Secret.TargetPath)));
            }
        }

        builder.AppendLine("secrets:");
        foreach (var resource in resources)
        {
            builder.Append("  ").Append(QuoteYaml(resource.Key)).AppendLine(":");
            builder.Append("    file: ").AppendLine(QuoteYaml(resource.SourcePath));
        }

        return builder.ToString();
    }

    private static string BuildRetainedSwarmSecretsOverride(
        IReadOnlyList<StackRetainedSwarmSecret> secrets)
    {
        var builder = new StringBuilder();
        var serviceGroups = secrets
            .SelectMany(secret => secret.Mounts.Select(mount => (Secret: secret, Mount: mount)))
            .GroupBy(static item => item.Mount.ServiceName, StringComparer.OrdinalIgnoreCase)
            .OrderBy(static group => group.Key, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (serviceGroups.Length > 0)
        {
            builder.AppendLine("services:");
            foreach (var serviceGroup in serviceGroups)
            {
                builder.Append("  ").Append(QuoteYaml(serviceGroup.Key)).AppendLine(":");
                builder.AppendLine("    secrets:");
                foreach (var item in serviceGroup
                             .OrderBy(static item => item.Secret.ComposeResourceName, StringComparer.OrdinalIgnoreCase)
                             .ThenBy(static item => item.Mount.TargetName, StringComparer.OrdinalIgnoreCase))
                {
                    builder.Append("      - source: ").AppendLine(QuoteYaml(item.Secret.ComposeResourceName));
                    builder.Append("        target: ").AppendLine(QuoteYaml(item.Mount.TargetName));
                }
            }
        }

        builder.AppendLine("secrets:");
        foreach (var secret in secrets
                     .OrderBy(static secret => secret.ComposeResourceName, StringComparer.OrdinalIgnoreCase))
        {
            builder.Append("  ").Append(QuoteYaml(secret.ComposeResourceName)).AppendLine(":");
            builder.AppendLine("    external: true");
            builder.Append("    name: ").AppendLine(QuoteYaml(secret.DockerResourceName));
        }

        return builder.ToString();
    }

    private static string BuildRetainedSwarmConfigsOverride(
        IReadOnlyList<StackRetainedSwarmConfig> configs)
    {
        var builder = new StringBuilder();
        var serviceGroups = configs
            .SelectMany(config => config.Mounts.Select(mount => (Config: config, Mount: mount)))
            .GroupBy(static item => item.Mount.ServiceName, StringComparer.OrdinalIgnoreCase)
            .OrderBy(static group => group.Key, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (serviceGroups.Length > 0)
        {
            builder.AppendLine("services:");
            foreach (var serviceGroup in serviceGroups)
            {
                builder.Append("  ").Append(QuoteYaml(serviceGroup.Key)).AppendLine(":");
                builder.AppendLine("    configs:");
                foreach (var item in serviceGroup
                             .OrderBy(static item => item.Config.ComposeResourceName, StringComparer.OrdinalIgnoreCase)
                             .ThenBy(static item => item.Mount.TargetName, StringComparer.OrdinalIgnoreCase))
                {
                    builder.Append("      - source: ").AppendLine(QuoteYaml(item.Config.ComposeResourceName));
                    builder.Append("        target: ").AppendLine(QuoteYaml(item.Mount.TargetName));
                }
            }
        }

        builder.AppendLine("configs:");
        foreach (var config in configs
                     .OrderBy(static config => config.ComposeResourceName, StringComparer.OrdinalIgnoreCase))
        {
            builder.Append("  ").Append(QuoteYaml(config.ComposeResourceName)).AppendLine(":");
            builder.AppendLine("    external: true");
            builder.Append("    name: ").AppendLine(QuoteYaml(config.DockerResourceName));
        }

        return builder.ToString();
    }

    private static string NormalizeSwarmSecretKey(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            builder.Append(char.IsAsciiLetterOrDigit(character) || character is '-' or '_'
                ? char.ToLowerInvariant(character)
                : '-');
        }

        return builder.Length == 0 ? "secret" : builder.ToString();
    }

    private static string QuoteYaml(string value)
        => $"'{value.Replace("'", "''", StringComparison.Ordinal)}'";

    private static void TryRestrictFilePermissions(string path)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return;

        try
        {
            System.IO.File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch
        {
            // Best effort. The file is still under Citadel's generated stack directory.
        }
    }

    private static void TryRestrictDirectoryPermissions(string path)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return;

        try
        {
            System.IO.File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        catch
        {
            // Best effort. The directory is still under Citadel's generated stack directory.
        }
    }

    private async IAsyncEnumerable<StackApplyResult> RunDockerComposeUpAsync(
        ComposeInvocation compose,
        IReadOnlyList<string>? serviceNames,
        bool pullImages,
        string workingDirectory,
        Dictionary<string, string> environmentVariables,
        string? dockerConfigDirectory,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        int? finalExitCode = null;

        await foreach (var output in commandExecutor.StreamAsync(
            DockerExecutable,
            BuildComposeUpArguments(compose, serviceNames, pullImages),
            environmentVariables,
            workingDirectory,
            dockerConfigDirectory,
            cancellationToken))
        {
            if (!string.IsNullOrWhiteSpace(output.StdOut))
            {
                yield return StackApplyResult.StdOut(output.StdOut);
            }

            if (!string.IsNullOrWhiteSpace(output.StdErr))
            {
                yield return StackApplyResult.StdErr(output.StdErr);
            }

            if (output.ExitCode is int exitCode)
            {
                finalExitCode = exitCode;
            }
        }

        if (finalExitCode.HasValue)
        {
            yield return StackApplyResult.Finished(finalExitCode.Value);
        }
    }

    private async IAsyncEnumerable<StackApplyResult> RunDockerStackDeployAsync(
        IReadOnlyList<string> composeFilePaths,
        string stackNamespace,
        bool pullImages,
        bool withRegistryAuth,
        string workingDirectory,
        Dictionary<string, string> environmentVariables,
        string dockerConfigDirectory,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(SwarmDeployTimeout);
        int? finalExitCode = null;
        var timedOut = false;

        var outputEnumerator = commandExecutor.StreamAsync(
            DockerExecutable,
            BuildStackDeployArguments(composeFilePaths, stackNamespace, pullImages, withRegistryAuth),
            environmentVariables,
            workingDirectory,
            dockerConfigDirectory,
            timeout.Token).GetAsyncEnumerator(timeout.Token);
        try
        {
            while (true)
            {
                var next = await ReadProcessOutputAsync(outputEnumerator);
                if (next.Error is OperationCanceledException && !cancellationToken.IsCancellationRequested)
                {
                    timedOut = true;
                    break;
                }
                if (next.Error is not null)
                    throw next.Error;
                if (!next.HasOutput || next.Output is null)
                    break;

                var output = next.Output;
                if (!string.IsNullOrWhiteSpace(output.StdOut))
                    yield return StackApplyResult.StdOut(output.StdOut);

                if (!string.IsNullOrWhiteSpace(output.StdErr))
                    yield return StackApplyResult.StdErr(output.StdErr);

                if (output.ExitCode is int exitCode)
                    finalExitCode = exitCode;
            }
        }
        finally
        {
            await outputEnumerator.DisposeAsync();
        }

        if (timedOut)
        {
            yield return StackApplyResult.StdErr("docker stack deploy timed out after 5 minutes.");
            yield return StackApplyResult.Finished(124);
        }
        else if (finalExitCode.HasValue)
        {
            yield return StackApplyResult.Finished(finalExitCode.Value);
        }
    }

    private static async Task<(bool HasOutput, ProcessOutput? Output, Exception? Error)> ReadProcessOutputAsync(
        IAsyncEnumerator<ProcessOutput> enumerator)
    {
        try
        {
            return await enumerator.MoveNextAsync()
                ? (true, enumerator.Current, null)
                : (false, null, null);
        }
        catch (Exception ex)
        {
            return (false, null, ex);
        }
    }

    internal static string[] BuildStackDeployArguments(
        IReadOnlyList<string> composeFilePaths,
        string stackNamespace,
        bool pullImages,
        bool withRegistryAuth)
    {
        var args = new List<string> { "stack", "deploy" };
        foreach (var composeFilePath in composeFilePaths)
        {
            args.Add("--compose-file");
            args.Add(composeFilePath);
        }

        args.Add("--prune");
        args.Add("--resolve-image");
        args.Add(pullImages ? "always" : "changed");
        if (withRegistryAuth)
            args.Add("--with-registry-auth");
        args.Add("--detach=true");
        args.Add(stackNamespace);
        return [.. args];
    }

    private async IAsyncEnumerable<StackApplyResult> RunDockerComposeDownAsync(
        ComposeInvocation compose,
        string workingDirectory,
        Dictionary<string, string> environmentVariables,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        int? finalExitCode = null;

        await foreach (var output in commandExecutor.StreamAsync(
            DockerExecutable,
            BuildComposeDownArguments(compose),
            environmentVariables,
            workingDirectory,
            cancellationToken: cancellationToken))
        {
            if (!string.IsNullOrWhiteSpace(output.StdOut))
            {
                yield return StackApplyResult.StdOut(output.StdOut);
            }

            if (!string.IsNullOrWhiteSpace(output.StdErr))
            {
                var filteredStdErr = FilterComposeDownStdErr(output.StdErr);
                if (!string.IsNullOrWhiteSpace(filteredStdErr))
                {
                    yield return StackApplyResult.StdErr(filteredStdErr);
                }
            }

            if (output.ExitCode is int exitCode)
            {
                finalExitCode = exitCode;
            }
        }

        if (finalExitCode.HasValue)
        {
            yield return StackApplyResult.Finished(finalExitCode.Value);
        }
    }

    private static string FilterComposeDownStdErr(string stdErr)
    {
        var lines = stdErr
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n');

        var visibleLines = lines
            .Where(line => !IsComposeMissingVariableWarning(line))
            .ToArray();

        return string.Join(Environment.NewLine, visibleLines).TrimEnd();
    }

    private static bool IsComposeMissingVariableWarning(string line)
        => line.Contains(" variable is not set. Defaulting to a blank string.", StringComparison.Ordinal)
            && (line.Contains("level=warning", StringComparison.OrdinalIgnoreCase)
                || line.Contains("level=warn", StringComparison.OrdinalIgnoreCase)
                || line.Contains("warn", StringComparison.OrdinalIgnoreCase)
                || line.Contains("The \"", StringComparison.Ordinal)
                || line.Contains("The \\\"", StringComparison.Ordinal));

    private static string[] BuildComposeUpArguments(
        ComposeInvocation compose,
        IReadOnlyList<string>? serviceNames,
        bool pullImages)
    {
        var args = BuildComposeBaseArguments(compose);

        args.Add("up");
        args.Add("-d");
        if (pullImages)
        {
            args.Add("--pull");
            args.Add("always");
        }

        if (serviceNames is { Count: > 0 })
        {
            args.AddRange(serviceNames.Where(serviceName => !string.IsNullOrWhiteSpace(serviceName)));
        }

        return [.. args];
    }

    private static string[] BuildComposeDownArguments(ComposeInvocation compose)
    {
        var args = BuildComposeBaseArguments(compose);
        args.Add("down");

        return [.. args];
    }

    private async Task<ComposeStatusInspection> InspectComposeStatusAsync(
        ComposeInvocation compose,
        string workingDirectory,
        Dictionary<string, string> environmentVariables,
        CancellationToken cancellationToken)
    {
        await delayAsync(ComposeStatusSettleDelay, cancellationToken);

        var result = await commandExecutor.ExecuteAsync(
            DockerExecutable,
            BuildComposePsJsonArguments(compose),
            environmentVariables,
            workingDirectory,
            cancellationToken);

        if (!result.IsSuccess
            || result.StandardOutputTruncated
            || string.IsNullOrWhiteSpace(result.StandardOutput))
            return ComposeStatusInspection.Unknown;

        var containers = ParseComposePsJson(result.StandardOutput);
        return EvaluateComposeStatus(containers);
    }

    private static string[] BuildComposePsJsonArguments(ComposeInvocation compose)
    {
        var args = BuildComposeBaseArguments(compose);
        args.Add("ps");
        args.Add("--all");
        args.Add("--format");
        args.Add("json");

        return [.. args];
    }

    private static IReadOnlyList<ComposePsContainer> ParseComposePsJson(string output)
    {
        var trimmed = output.Trim();
        if (trimmed.Length == 0)
            return [];

        try
        {
            using var document = JsonDocument.Parse(trimmed);
            if (document.RootElement.ValueKind == JsonValueKind.Array)
            {
                return document.RootElement
                    .EnumerateArray()
                    .Select(ParseComposePsContainer)
                    .ToArray();
            }

            if (document.RootElement.ValueKind == JsonValueKind.Object)
                return [ParseComposePsContainer(document.RootElement)];
        }
        catch (JsonException)
        {
            var containers = new List<ComposePsContainer>();
            foreach (var line in trimmed.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                try
                {
                    using var document = JsonDocument.Parse(line);
                    if (document.RootElement.ValueKind == JsonValueKind.Object)
                        containers.Add(ParseComposePsContainer(document.RootElement));
                }
                catch (JsonException)
                {
                    return [];
                }
            }

            return containers;
        }

        return [];
    }

    private static ComposePsContainer ParseComposePsContainer(JsonElement element)
        => new(
            State: GetString(element, "State"),
            Health: GetString(element, "Health"),
            ExitCode: GetInt(element, "ExitCode"));

    private static ComposeStatusInspection EvaluateComposeStatus(IReadOnlyList<ComposePsContainer> containers)
    {
        if (containers.Count == 0)
            return ComposeStatusInspection.Unknown;

        var hasRunning = false;
        var hasPending = false;
        var hasPaused = false;
        var hasStopped = false;
        var hasDegraded = false;

        foreach (var container in containers)
        {
            var state = container.State.Trim().ToLowerInvariant();
            var health = container.Health.Trim().ToLowerInvariant();

            if (health == "unhealthy" || state is "dead" or "removing")
            {
                hasDegraded = true;
                continue;
            }

            if (state == "exited")
            {
                if (container.ExitCode is > 0)
                {
                    hasDegraded = true;
                }
                else
                {
                    hasStopped = true;
                }

                continue;
            }

            if (state == "running")
            {
                if (health == "starting")
                {
                    hasPending = true;
                }
                else
                {
                    hasRunning = true;
                }

                continue;
            }

            if (state == "paused")
            {
                hasPaused = true;
                continue;
            }

            if (state is "created" or "restarting")
            {
                hasPending = true;
                continue;
            }

            hasDegraded = true;
        }

        if (hasDegraded)
            return new("Degraded");

        if (hasPending)
            return new("Pending");

        if (hasPaused)
            return hasRunning || hasStopped
                ? new("Degraded")
                : new("Paused");

        if (hasRunning)
            return hasStopped
                ? new("Degraded")
                : new("Healthy");

        return hasStopped
            ? new("Stopped")
            : ComposeStatusInspection.Unknown;
    }

    private static string GetString(JsonElement element, string propertyName)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase)
                && property.Value.ValueKind == JsonValueKind.String)
            {
                return property.Value.GetString() ?? string.Empty;
            }
        }

        return string.Empty;
    }

    private static int? GetInt(JsonElement element, string propertyName)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (!string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase))
                continue;

            if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt32(out var value))
                return value;

            if (property.Value.ValueKind == JsonValueKind.String
                && int.TryParse(property.Value.GetString(), out value))
            {
                return value;
            }
        }

        return null;
    }

    private static List<string> BuildComposeBaseArguments(ComposeInvocation compose)
    {
        var args = new List<string> { "compose" };

        if (!string.IsNullOrWhiteSpace(compose.ProjectDirectory))
        {
            args.Add("--project-directory");
            args.Add(compose.ProjectDirectory);
        }

        if (!string.IsNullOrWhiteSpace(compose.ProjectName))
        {
            args.Add("-p");
            args.Add(compose.ProjectName);
        }

        foreach (var envFilePath in compose.EnvFilePaths)
        {
            args.Add("--env-file");
            args.Add(envFilePath);
        }

        foreach (var composeFilePath in compose.ComposeFilePaths)
        {
            args.Add("-f");
            args.Add(composeFilePath);
        }

        return args;
    }

    private sealed record ComposeInvocation(
        IReadOnlyList<string> ComposeFilePaths,
        IReadOnlyList<string> EnvFilePaths,
        string? ProjectName,
        string? ProjectDirectory);

    private sealed record MountedSecretFiles(string SecretsDirectory, string OverrideFilePath);

    private sealed record ComposePsContainer(string State, string Health, int? ExitCode);

    private sealed record ComposeStatusInspection(string? Status)
    {
        public static ComposeStatusInspection Unknown { get; } = new((string?)null);
    }

    private static Dictionary<string, string> BuildProcessEnvironment(IEnumerable<string>? environmentVariables)
    {
        var env = new Dictionary<string, string>(StringComparer.Ordinal);

        if (environmentVariables is not null)
        {
            foreach (var variable in environmentVariables)
            {
                if (string.IsNullOrWhiteSpace(variable))
                {
                    continue;
                }

                var separatorIndex = variable.IndexOf('=');
                if (separatorIndex <= 0)
                {
                    continue;
                }

                env[variable[..separatorIndex]] = variable[(separatorIndex + 1)..];
            }
        }

        env.TryAdd("COMPOSE_ANSI", "never");
        env.TryAdd("COMPOSE_PROGRESS", "plain");

        return env;
    }

    private static async Task<Dictionary<string, string>> BuildSwarmProcessEnvironmentAsync(
        IReadOnlyList<string> envFilePaths,
        IEnumerable<string>? environmentVariables,
        CancellationToken cancellationToken)
    {
        var environment = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var envFilePath in envFilePaths)
        {
            foreach (var line in await System.IO.File.ReadAllLinesAsync(envFilePath, cancellationToken))
            {
                var value = line.Trim();
                if (value.Length == 0 || value.StartsWith('#'))
                    continue;
                if (value.StartsWith("export ", StringComparison.Ordinal))
                    value = value[7..].TrimStart();

                var separatorIndex = value.IndexOf('=');
                if (separatorIndex <= 0)
                    continue;

                var name = value[..separatorIndex].Trim();
                var content = value[(separatorIndex + 1)..].Trim();
                if (content.Length >= 2
                    && ((content[0] == '"' && content[^1] == '"')
                        || (content[0] == '\'' && content[^1] == '\'')))
                {
                    content = content[1..^1];
                }

                environment[name] = content;
            }
        }

        foreach (var (name, value) in BuildProcessEnvironment(environmentVariables))
            environment[name] = value;

        return environment;
    }

    private async IAsyncEnumerable<StackApplyResult> RunStackCommandAsync(
        StackCommand stackCommand,
        string rootWorkingDirectory,
        Dictionary<string, string> environmentVariables,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var commandWorkingDirectory = ResolveCommandWorkingDirectory(rootWorkingDirectory, stackCommand.Path);

        if (!Directory.Exists(commandWorkingDirectory))
        {
            yield return StackApplyResult.StdErr($"Command path '{stackCommand.Path}' does not exist.");

            yield break;
        }

        foreach (var command in stackCommand.Commands)
        {
            if (string.IsNullOrWhiteSpace(command))
            {
                continue;
            }

            await foreach (var result in RunShellCommandAsync(
                command,
                commandWorkingDirectory,
                environmentVariables,
                cancellationToken))
            {
                yield return result;

                if (result.Type == StackApplyEventType.CommandCompleted && result.ExitCode != 0)
                {
                    yield break;
                }
            }
        }
    }

    private async IAsyncEnumerable<StackApplyResult> RunShellCommandAsync(
        string command,
        string workingDirectory,
        IDictionary<string, string> environmentVariables,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var (fileName, arguments) = BuildShellInvocation(command);
        int? finalExitCode = null;

        await foreach (var output in commandExecutor.StreamAsync(
            fileName,
            arguments,
            environmentVariables,
            workingDirectory,
            cancellationToken: cancellationToken))
        {
            if (!string.IsNullOrWhiteSpace(output.StdOut))
            {
                yield return StackApplyResult.StdOut(output.StdOut);
            }

            if (!string.IsNullOrWhiteSpace(output.StdErr))
            {
                yield return StackApplyResult.StdErr(output.StdErr);
            }

            if (output.ExitCode is int exitCode)
            {
                finalExitCode = exitCode;
            }
        }

        if (finalExitCode.HasValue)
        {
            yield return StackApplyResult.Finished(finalExitCode.Value);
        }
    }

    private static string ResolveCommandWorkingDirectory(string rootWorkingDirectory, string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path == "./")
        {
            return rootWorkingDirectory;
        }

        var fullPath = Path.GetFullPath(Path.IsPathRooted(path)
            ? path
            : Path.Combine(rootWorkingDirectory, path));

        // Guard against directory traversal
        var root = Path.GetFullPath(rootWorkingDirectory);
        if (!root.EndsWith(Path.DirectorySeparatorChar))
        {
            root += Path.DirectorySeparatorChar;
        }

        if (!fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Path escapes stack directory.");
        }

        return fullPath;
    }

    private static (string FileName, string[] Arguments) BuildShellInvocation(string command)
        => RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? ("powershell", ["-NoProfile", "-NonInteractive", "-Command", command])
            : ("/bin/sh", ["-lc", command]);

    private static string SanitizeSegment(string value)
    {
        var invalidChars = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            builder.Append(Array.IndexOf(invalidChars, c) >= 0 ? '_' : c);
        }

        return builder.Length == 0 ? "stack" : builder.ToString();
    }

    private static string BuildDockerConfig(string authToken, string registryHost)
    {
        return $$"""
        {
            "auths": {
                "{{registryHost}}": {
                    "auth": "{{authToken}}"
                }
            }
        }
        """;
    }

    private sealed record StagedSourceResult(string? RootPath, string? ErrorMessage)
    {
        public static StagedSourceResult Empty { get; } = new(null, null);

        public static StagedSourceResult Success(string rootPath) => new(rootPath, null);

        public static StagedSourceResult Failure(string errorMessage) => new(null, errorMessage);
    }
}
