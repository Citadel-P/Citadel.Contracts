using Polly;
using Polly.Timeout;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Channels;

namespace Hosting.DockerClient.Services;

public interface ICommandExecutor
{
    Task<ProcessExecutionResult> ExecuteAsync(string fileName, IEnumerable<string> arguments,
        IDictionary<string, string>? environmentVariables = null, string? workingDirectory = null, CancellationToken cancellationToken = default);

    Task<ProcessBinaryExecutionResult> ExecuteBoundedAsync(
        string fileName,
        IEnumerable<string> arguments,
        int maximumStandardOutputBytes,
        int maximumStandardErrorBytes,
        IDictionary<string, string>? environmentVariables = null,
        string? workingDirectory = null,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<ProcessOutput> StreamAsync(string fileName, IEnumerable<string> arguments,
        IDictionary<string, string>? environmentVariables = null, string? workingDirectory = null, string? dockerConfigDirectory = null, CancellationToken cancellationToken = default);
}

public sealed record ProcessExecutionResult(
    int ExitCode,
    string StandardOutput,
    string StandardError,
    bool StandardOutputTruncated = false,
    bool StandardErrorTruncated = false)
{
    public bool IsSuccess => ExitCode == 0;
}

public sealed record ProcessBinaryExecutionResult(
    int ExitCode,
    ReadOnlyMemory<byte> StandardOutput,
    string StandardError,
    bool StandardOutputTruncated)
{
    public bool IsSuccess => ExitCode == 0;
}

public sealed record ProcessOutput(string? StdOut, string? StdErr, int? ExitCode = null);

internal sealed class CommandExecutor : ICommandExecutor
{
    internal const int MaximumCapturedStandardOutputBytes = 4 * 1024 * 1024;
    internal const int MaximumCapturedStandardErrorBytes = 1024 * 1024;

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
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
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

    public async Task<ProcessBinaryExecutionResult> ExecuteBoundedAsync(
        string fileName,
        IEnumerable<string> arguments,
        int maximumStandardOutputBytes,
        int maximumStandardErrorBytes,
        IDictionary<string, string>? environmentVariables = null,
        string? workingDirectory = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maximumStandardOutputBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(maximumStandardErrorBytes);

        var args = arguments as string[] ?? [.. arguments];

        try
        {
            return await ExecuteBoundedCoreAsync(
                fileName,
                args,
                maximumStandardOutputBytes,
                maximumStandardErrorBytes,
                environmentVariables,
                workingDirectory,
                cancellationToken);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new ProcessBinaryExecutionResult(
                -2,
                ReadOnlyMemory<byte>.Empty,
                "Process timed out.",
                StandardOutputTruncated: false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new ProcessBinaryExecutionResult(
                -1,
                ReadOnlyMemory<byte>.Empty,
                ex.ToString(),
                StandardOutputTruncated: false);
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

        var stdoutTask = ReadBoundedAsync(
            process.StandardOutput.BaseStream,
            MaximumCapturedStandardOutputBytes,
            terminateOnLimit: false,
            onLimitReached: null,
            cancellationToken);
        var stderrTask = ReadBoundedAsync(
            process.StandardError.BaseStream,
            MaximumCapturedStandardErrorBytes,
            terminateOnLimit: false,
            onLimitReached: null,
            cancellationToken);

        try
        {
            await process.WaitForExitAsync(cancellationToken);

            var stdout = await stdoutTask;
            var stderr = await stderrTask;
            return new ProcessExecutionResult(
                process.ExitCode,
                Encoding.UTF8.GetString(stdout.Bytes),
                Encoding.UTF8.GetString(stderr.Bytes),
                stdout.IsTruncated,
                stderr.IsTruncated);
        }
        finally
        {
            if (!process.HasExited)
                TryKill(process);

            try
            {
                await process.WaitForExitAsync(CancellationToken.None)
                    .WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch
            {
            }

            await ObserveReadsAsync(stdoutTask, stderrTask);
        }
    }

    private static async Task<ProcessBinaryExecutionResult> ExecuteBoundedCoreAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        int maximumStandardOutputBytes,
        int maximumStandardErrorBytes,
        IDictionary<string, string>? environmentVariables,
        string? workingDirectory,
        CancellationToken cancellationToken)
    {
        var startInfo = CreateStartInfo(fileName, arguments, environmentVariables, workingDirectory);

        using var process = new Process
        {
            StartInfo = startInfo
        };
        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            timeoutCts.Token);

        process.Start();

        var stdoutTask = ReadBoundedAsync(
            process.StandardOutput.BaseStream,
            maximumStandardOutputBytes,
            terminateOnLimit: true,
            () => TryKill(process),
            linkedCts.Token);
        var stderrTask = ReadBoundedAsync(
            process.StandardError.BaseStream,
            maximumStandardErrorBytes,
            terminateOnLimit: false,
            onLimitReached: null,
            linkedCts.Token);

        try
        {
            await process.WaitForExitAsync(linkedCts.Token);
            var stdout = await stdoutTask;
            var stderr = await stderrTask;

            return new ProcessBinaryExecutionResult(
                process.ExitCode,
                stdout.Bytes,
                Encoding.UTF8.GetString(stderr.Bytes),
                stdout.IsTruncated);
        }
        finally
        {
            if (!process.HasExited)
                TryKill(process);

            await ObserveReadsAsync(stdoutTask, stderrTask);
        }
    }

    private static ProcessStartInfo CreateStartInfo(
        string fileName,
        IReadOnlyList<string> arguments,
        IDictionary<string, string>? environmentVariables,
        string? workingDirectory)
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
            startInfo.ArgumentList.Add(arg);

        if (environmentVariables is not null)
        {
            foreach (var kv in environmentVariables)
                startInfo.Environment[kv.Key] = kv.Value;
        }

        return startInfo;
    }

    private static async Task<BoundedReadResult> ReadBoundedAsync(
        Stream stream,
        int maximumBytes,
        bool terminateOnLimit,
        Action? onLimitReached,
        CancellationToken cancellationToken)
    {
        const int bufferSize = 16 * 1024;
        var initialCapacity = Math.Min(maximumBytes, 64 * 1024);
        using var output = new MemoryStream(initialCapacity);
        var buffer = new byte[bufferSize];
        var isTruncated = false;

        while (true)
        {
            int bytesRead;
            try
            {
                bytesRead = await stream.ReadAsync(buffer, cancellationToken);
            }
            catch (IOException) when (isTruncated)
            {
                break;
            }

            if (bytesRead == 0)
                break;

            var remaining = maximumBytes - checked((int)output.Length);
            if (remaining > 0)
                output.Write(buffer, 0, Math.Min(remaining, bytesRead));

            if (bytesRead <= remaining)
                continue;

            isTruncated = true;
            if (terminateOnLimit)
            {
                onLimitReached?.Invoke();
                break;
            }
        }

        return new BoundedReadResult(output.ToArray(), isTruncated);
    }

    private static async Task ObserveReadsAsync(Task stdoutTask, Task stderrTask)
    {
        var reads = Task.WhenAll(stdoutTask, stderrTask);
        try
        {
            await reads.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch
        {
            _ = ObserveCompletionAsync(reads);
        }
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

        if (exe.Equals("git", StringComparison.OrdinalIgnoreCase))
            return FindGitCommand(args) is "ls-remote" or "rev-parse" or "fetch" or "cat-file" or "ls-tree" or "diff";

        return exe.Equals("shoutrrr", StringComparison.OrdinalIgnoreCase)
            && args.Count > 0
            && args[0].Equals("verify", StringComparison.OrdinalIgnoreCase);
    }

    private static string? FindGitCommand(IReadOnlyList<string> args)
    {
        for (var index = 0; index < args.Count; index++)
        {
            var argument = args[index];
            if (argument is "-c" or "-C")
            {
                index++;
                continue;
            }

            if (!argument.StartsWith("-", StringComparison.Ordinal))
                return argument;
        }

        return null;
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

    private sealed record BoundedReadResult(byte[] Bytes, bool IsTruncated);
}
