using Hosting.Common;
using Hosting.DockerClient.Models.Stacks;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace Hosting.DockerClient.Services;

public interface IStackService
{
    IAsyncEnumerable<StackApplyResult> ApplyStreamAsync(StackApplyCommand applyCommand, CancellationToken cancellationToken = default);
}

internal class StackService(ICommandExecutor commandExecutor) : IStackService
{
    private const string DockerExecutable = "docker";
    private const string ComposeFileName = "compose.yml";
    private const string DockerConfigDirectory = "docker-config";

    public async IAsyncEnumerable<StackApplyResult> ApplyStreamAsync(StackApplyCommand applyCommand, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var isSourceBackedApply = !string.IsNullOrWhiteSpace(applyCommand.SourceWorkingDirectory)
            && applyCommand.SourceComposeFilePaths is { Count: > 0 };

        var workingDirectory = isSourceBackedApply
            ? Path.GetFullPath(applyCommand.SourceWorkingDirectory!)
            : Path.Combine(Constants.StacksDir, SanitizeSegment(applyCommand.StackName));
        Directory.CreateDirectory(workingDirectory);

        var encodingWithoutBOM = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var generatedFilesDirectory = isSourceBackedApply
            ? Path.GetFullPath(applyCommand.GeneratedFilesDirectory ?? Path.Combine(workingDirectory, ".citadel"))
            : workingDirectory;
        Directory.CreateDirectory(generatedFilesDirectory);

        IReadOnlyList<string> composeFilePaths;
        if (isSourceBackedApply)
        {
            var sourceComposeFilePaths = applyCommand.SourceComposeFilePaths!
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Select(Path.GetFullPath)
                .ToList();

            if (!string.IsNullOrWhiteSpace(applyCommand.LabelsOverrideFilePath))
            {
                sourceComposeFilePaths.Add(Path.GetFullPath(applyCommand.LabelsOverrideFilePath));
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
                .Select(Path.GetFullPath)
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

        var processEnvironment = BuildProcessEnvironment(applyCommand.EnvironmentVariables);

        string? dockerConfigDirectory = null;
        try
        {
            var isServiceScopedApply = applyCommand.ServiceNames is { Count: > 0 };

            if (applyCommand.DestroyBeforeDeploy && !isServiceScopedApply)
            {
                yield return StackApplyResult.SystemMessage("Cleaning up before deploy...");

                await foreach (var result in RunDockerComposeDownAsync(
                    new ComposeInvocation(composeFilePaths, envFilePaths, applyCommand.ProjectName, workingDirectory),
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

            if (applyCommand.RegistryAuth is not null)
            {
                yield return StackApplyResult.SystemMessage($"Setting up registry config for: {applyCommand.RegistryName}...");

                dockerConfigDirectory = Path.Combine(generatedFilesDirectory, DockerConfigDirectory);

                Directory.CreateDirectory(dockerConfigDirectory);

                await System.IO.File.WriteAllTextAsync(
                    Path.Combine(dockerConfigDirectory, "config.json"),
                    BuildDockerConfig(applyCommand.RegistryAuth, applyCommand.RegistryHost ?? "https://index.docker.io/v1/"),
                    encodingWithoutBOM,
                    cancellationToken);
            }

            await foreach (var result in RunDockerComposeUpAsync(
                new ComposeInvocation(composeFilePaths, envFilePaths, applyCommand.ProjectName, workingDirectory),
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
        }
        finally
        {
            DeleteGeneratedEnvFile(generatedEnvFilePath);
            DeleteGeneratedDockerConfigDirectory(dockerConfigDirectory);
        }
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

        env.TryAdd("COMPOSE_ANSI", "always");
        env.TryAdd("COMPOSE_PROGRESS", "tty");

        return env;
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
}
