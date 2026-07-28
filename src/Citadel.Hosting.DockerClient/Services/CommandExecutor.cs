using Polly;
using Polly.Timeout;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace Hosting.DockerClient.Services;

public interface ICommandExecutor
{
    Task<ProcessExecutionResult> ExecuteAsync(string fileName, IEnumerable<string> arguments,
        IDictionary<string, string>? environmentVariables = null, string? workingDirectory = null, CancellationToken cancellationToken = default);

    IAsyncEnumerable<ProcessOutput> StreamAsync(string fileName, IEnumerable<string> arguments,
        IDictionary<string, string>? environmentVariables = null, string? workingDirectory = null, string? dockerConfigDirectory = null, CancellationToken cancellationToken = default);
}

public sealed record ProcessExecutionResult(int ExitCode, string StandardOutput, string StandardError)
{
    public bool IsSuccess => ExitCode == 0;
}

public sealed record ProcessOutput(string? StdOut, string? StdErr, int? ExitCode = null);

internal sealed class CommandExecutor : ICommandExecutor
{
    private static readonly AsyncPolicy<ProcessExecutionResult> TimeoutPolicy =
        Policy.TimeoutAsync<ProcessExecutionResult>(TimeSpan.FromSeconds(120));

    private static readonly AsyncPolicy<ProcessExecutionResult> RetryPolicy =
        Policy<ProcessExecutionResult>
            .Handle<TimeoutRejectedException>()
            .OrResult(IsTransientFailure)
            .WaitAndRetryAsync(
                retryCount: 3,
                sleepDurationProvider: attempt =>
                {
                    var baseDelay = TimeSpan.FromSeconds(Math.Pow(2, attempt));
                    var jitter = TimeSpan.FromMilliseconds(Random.Shared.Next(0, 250));
                    return baseDelay + jitter;
                });

    private static readonly AsyncPolicy<ProcessExecutionResult> ResiliencePolicy =
        Policy.WrapAsync(RetryPolicy, TimeoutPolicy);

    public async Task<ProcessExecutionResult> ExecuteAsync(
        string fileName,
        IEnumerable<string> arguments,
        IDictionary<string, string>? environmentVariables = null,
        string? workingDirectory = null,
        CancellationToken cancellationToken = default)
    {
        var args = arguments as string[] ?? [.. arguments];
        var policy = ShouldRetry(fileName, args)
            ? ResiliencePolicy
            : TimeoutPolicy;

        try
        {
            return await policy.ExecuteAsync(
                async ct => await ExecuteCoreAsync(
                    fileName,
                    args,
                    environmentVariables,
                    workingDirectory,
                    ct),
                cancellationToken);
        }
        catch (TimeoutRejectedException)
        {
            return new ProcessExecutionResult(
                -2,
                string.Empty,
                "Process timed out.");
        }
        catch (Exception ex)
        {
            return new ProcessExecutionResult(
                -1,
                string.Empty,
                ex.ToString());
        }
    }

    public async IAsyncEnumerable<ProcessOutput> StreamAsync(
        string fileName,
        IEnumerable<string> arguments,
        IDictionary<string, string>? environmentVariables = null,
        string? workingDirectory = null,
        string? dockerConfigDirectory = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var args = arguments as string[] ?? [.. arguments];

        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory ?? string.Empty,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var arg in args)
        {
            startInfo.ArgumentList.Add(arg);
        }

        if (environmentVariables is not null)
        {
            foreach (var kv in environmentVariables)
            {
                startInfo.Environment[kv.Key] = kv.Value;
            }
        }

        if (!string.IsNullOrWhiteSpace(dockerConfigDirectory))
        {
            startInfo.Environment["DOCKER_CONFIG"] = dockerConfigDirectory;
        }

        using var process = new Process
        {
            StartInfo = startInfo,
            EnableRaisingEvents = true
        };

        process.Start();
        using var streamCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var streamToken = streamCts.Token;

        var channel = Channel.CreateBounded<ProcessOutput>(
            new BoundedChannelOptions(256)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.Wait
            });

        var stdoutTask = PumpStreamAsync(
            process.StandardOutput,
            isStdErr: false,
            channel.Writer,
            streamToken);

        var stderrTask = PumpStreamAsync(
            process.StandardError,
            isStdErr: true,
            channel.Writer,
            streamToken);

        var completionTask = CompleteStreamingProcessAsync(
            process,
            stdoutTask,
            stderrTask,
            channel.Writer,
            streamToken);

        try
        {
            await foreach (var item in channel.Reader.ReadAllAsync(cancellationToken))
            {
                yield return item;
            }

            await completionTask;
        }
        finally
        {
            await streamCts.CancelAsync();
            TryKill(process);
            channel.Writer.TryComplete();
            await ObserveCompletionAsync(completionTask);
        }
    }

    private static async Task CompleteStreamingProcessAsync(
        Process process,
        Task stdoutTask,
        Task stderrTask,
        ChannelWriter<ProcessOutput> writer,
        CancellationToken cancellationToken)
    {
        try
        {
            await Task.WhenAll(stdoutTask, stderrTask);
            await process.WaitForExitAsync(cancellationToken);
            await writer.WriteAsync(
                new ProcessOutput(
                    StdOut: null,
                    StdErr: null,
                    ExitCode: process.ExitCode),
                cancellationToken);
        }
        finally
        {
            writer.TryComplete();
        }
    }

    private static async Task ObserveCompletionAsync(Task completionTask)
    {
        try
        {
            await completionTask;
        }
        catch (OperationCanceledException)
        {
        }
        catch (ChannelClosedException)
        {
        }
        catch
        {
        }
    }

    private static async Task PumpStreamAsync(
        StreamReader reader,
        bool isStdErr,
        ChannelWriter<ProcessOutput> writer,
        CancellationToken ct)
    {
        while (true)
        {
            string? line;

            try
            {
                line = await reader.ReadLineAsync(ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            if (line is null)
            {
                break;
            }

            await writer.WriteAsync(
                isStdErr
                    ? new ProcessOutput(null, line)
                    : new ProcessOutput(line, null),
                ct);
        }
    }

    private static async Task<ProcessExecutionResult> ExecuteCoreAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        IDictionary<string, string>? environmentVariables,
        string? workingDirectory,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory ?? string.Empty,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var arg in arguments)
        {
            startInfo.ArgumentList.Add(arg);
        }

        if (environmentVariables is not null)
        {
            foreach (var kv in environmentVariables)
            {
                startInfo.Environment[kv.Key] = kv.Value;
            }
        }

        using var process = new Process
        {
            StartInfo = startInfo
        };

        process.Start();

        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);

        await process.WaitForExitAsync(cancellationToken);

        return new ProcessExecutionResult(
            process.ExitCode,
            await stdoutTask,
            await stderrTask);
    }

    private static bool IsTransientFailure(ProcessExecutionResult result)
    {
        var err = result.StandardError;

        if (string.IsNullOrWhiteSpace(err))
            return false;

        if (err.Contains("Authentication failed", StringComparison.OrdinalIgnoreCase) ||
            err.Contains("fatal: could not read Username", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return err.Contains("timeout", StringComparison.OrdinalIgnoreCase)
            || err.Contains("temporarily", StringComparison.OrdinalIgnoreCase)
            || err.Contains("connection", StringComparison.OrdinalIgnoreCase)
            || err.Contains("network", StringComparison.OrdinalIgnoreCase)
            || err.Contains("rate limit", StringComparison.OrdinalIgnoreCase);
    }

    private static bool ShouldRetry(string fileName, IReadOnlyList<string> args)
    {
        var exe = Path.GetFileNameWithoutExtension(fileName);

        if (exe.Equals("docker", StringComparison.OrdinalIgnoreCase)
            && args.Count > 0
            && args[0].Equals("compose", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
        }
    }
}
