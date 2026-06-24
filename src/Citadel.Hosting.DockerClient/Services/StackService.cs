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
        var workingDirectory = Path.Combine(Constants.StacksDir, SanitizeSegment(applyCommand.StackName));
        Directory.CreateDirectory(workingDirectory);

        var composeFilePath = Path.Combine(workingDirectory, ComposeFileName);

        var encodingWithoutBOM = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        await System.IO.File.WriteAllTextAsync(
            composeFilePath,
            applyCommand.ComposeFileContent,
            encodingWithoutBOM,
            cancellationToken);

        string? envFilePath = null;

        if (applyCommand.EnvironmentVariables is { Count: > 0 })
        {
            envFilePath = Path.Combine(
                workingDirectory,
                string.IsNullOrWhiteSpace(applyCommand.EnvironmentFilePath)
                    ? ".env"
                    : applyCommand.EnvironmentFilePath);

            var envDir = Path.GetDirectoryName(envFilePath);

            if (!string.IsNullOrWhiteSpace(envDir))
            {
                Directory.CreateDirectory(envDir);
            }

            await System.IO.File.WriteAllLinesAsync(
                envFilePath,
                applyCommand.EnvironmentVariables,
                encodingWithoutBOM,
                cancellationToken);
        }

        var processEnvironment = BuildProcessEnvironment(applyCommand.EnvironmentVariables);

        var isServiceScopedApply = applyCommand.ServiceNames is { Count: > 0 };

        if (applyCommand.DestroyBeforeDeploy && !isServiceScopedApply)
        {
            yield return StackApplyResult.SystemMessage("Cleaning up before deploy...");

            await foreach (var result in RunDockerComposeDownAsync(composeFilePath, cancellationToken))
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

        string? dockerConfigDirectory = null;

        if (applyCommand.RegistryAuth is not null)
        {
            yield return StackApplyResult.SystemMessage($"Setting up registry config for: {applyCommand.RegistryName}...");

            dockerConfigDirectory = Path.Combine(workingDirectory, DockerConfigDirectory);

            Directory.CreateDirectory(dockerConfigDirectory);

            await System.IO.File.WriteAllTextAsync(
                Path.Combine(dockerConfigDirectory, "config.json"),
                BuildDockerConfig(applyCommand.RegistryAuth, applyCommand.RegistryHost ?? "https://index.docker.io/v1/"),
                encodingWithoutBOM,
                cancellationToken);
        }

        await foreach (var result in RunDockerComposeUpAsync(
            composeFilePath,
            envFilePath,
            applyCommand.ProjectName,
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

    private async IAsyncEnumerable<StackApplyResult> RunDockerComposeUpAsync(
        string composeFilePath,
        string? envFilePath,
        string? projectName,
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
            BuildComposeUpArguments(composeFilePath, envFilePath, projectName, serviceNames, pullImages),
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
        string composeFilePath, 
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        int? finalExitCode = null;

        await foreach (var output in commandExecutor.StreamAsync(
            DockerExecutable,
            BuildComposeDownArguments(composeFilePath),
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
        string composeFilePath,
        string? envFilePath,
        string? projectName,
        IReadOnlyList<string>? serviceNames,
        bool pullImages)
    {
        var args = new List<string>
        {
            "compose",
            "-f",
            composeFilePath
        };

        if (!string.IsNullOrWhiteSpace(envFilePath))
        {
            args.Add("--env-file");
            args.Add(envFilePath);
        }

        if (!string.IsNullOrWhiteSpace(projectName))
        {
            args.Add("--project-name");
            args.Add(projectName);
        }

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

    private static string[] BuildComposeDownArguments(string composeFilePath)
    {
        var args = new List<string>
        {
            "compose",
            "-f",
            composeFilePath,
            "down"
        };

        return [.. args];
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
