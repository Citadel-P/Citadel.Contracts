using System.Diagnostics;
using Polly;
using Polly.Timeout;

namespace Hosting.DockerClient.Services;

public interface IProcessService
{
    Task<ProcessExecutionResult> ExecuteAsync(string fileName, IEnumerable<string> arguments,
        IDictionary<string, string>? environmentVariables = null, string? workingDirectory = null, CancellationToken cancellationToken = default);

    IAsyncEnumerable<ProcessOutput> StreamAsync(string fileName, IEnumerable<string> arguments,
        IDictionary<string, string>? environmentVariables = null, string? workingDirectory = null, CancellationToken cancellationToken = default);
}

public sealed record ProcessExecutionResult(int ExitCode, string StandardOutput, string StandardError)
{
    public bool IsSuccess => ExitCode == 0;
}

public sealed record ProcessOutput(string? StdOut, string? StdErr, bool IsCompleted);

internal sealed class ProcessService : IProcessService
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
        var policy = ShouldRetry(fileName, args) ? ResiliencePolicy : TimeoutPolicy;

        try
        {
            return await policy.ExecuteAsync(
                async ct => await ExecuteCoreAsync(fileName, args, environmentVariables, workingDirectory, ct),
                cancellationToken);
        }
        catch (TimeoutRejectedException)
        {
            return new ProcessExecutionResult(-2, string.Empty, "Process timed out.");
        }
        catch (Exception ex)
        {
            return new ProcessExecutionResult(-1, string.Empty, ex.ToString());
        }
    }

    public async IAsyncEnumerable<ProcessOutput> StreamAsync(
    string fileName,
    IEnumerable<string> arguments,
    IDictionary<string, string>? environmentVariables = null,
    string? workingDirectory = null,
    [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var args = arguments as string[] ?? [.. arguments];

        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory ?? string.Empty,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        foreach (var arg in args)
            startInfo.ArgumentList.Add(arg);

        if (environmentVariables != null)
        {
            foreach (var kvp in environmentVariables)
                startInfo.Environment[kvp.Key] = kvp.Value;
        }

        using var process = new Process { StartInfo = startInfo };
        process.Start();

        var stdout = ReadLinesAsync(process.StandardOutput, cancellationToken);
        var stderr = ReadLinesAsync(process.StandardError, cancellationToken);

        try
        {
            await foreach (var output in MergeAsync(stdout, stderr, cancellationToken))
            {
                yield return output;
            }

            await process.WaitForExitAsync(cancellationToken);

            yield return new ProcessOutput(null, null, IsCompleted: true);
        }
        finally
        {
            TryKill(process);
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
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        foreach (var arg in arguments)
            startInfo.ArgumentList.Add(arg);

        if (environmentVariables != null)
        {
            foreach (var kvp in environmentVariables)
                startInfo.Environment[kvp.Key] = kvp.Value;
        }

        using var process = new Process { StartInfo = startInfo };
        process.Start();

        try
        {
            var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);

            await process.WaitForExitAsync(cancellationToken);

            return new ProcessExecutionResult(
                process.ExitCode,
                await outputTask,
                await errorTask);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            throw;
        }
    }

    private static async IAsyncEnumerable<ProcessOutput> ReadLinesAsync(StreamReader reader,
     [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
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
                yield break;
            }

            if (line is null)
                yield break;

            yield return new ProcessOutput(line, null, false);
        }
    }

    private static async IAsyncEnumerable<ProcessOutput> MergeAsync(
        IAsyncEnumerable<ProcessOutput> stdout,
        IAsyncEnumerable<ProcessOutput> stderr,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var outEnum = stdout.GetAsyncEnumerator(ct);
        var errEnum = stderr.GetAsyncEnumerator(ct);

        try
        {
            while (true)
            {
                var outTask = outEnum.MoveNextAsync().AsTask();
                var errTask = errEnum.MoveNextAsync().AsTask();

                var completed = await Task.WhenAny(outTask, errTask);

                if (completed == outTask && outTask.Result)
                    yield return outEnum.Current;

                if (completed == errTask && errTask.Result)
                    yield return new ProcessOutput(null, errEnum.Current.StdOut, false);

                if (!outTask.Result && !errTask.Result)
                    break;
            }
        }
        finally
        {
            await outEnum.DisposeAsync();
            await errEnum.DisposeAsync();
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

        // docker compose -> NO retry (stateful, deterministic)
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
                process.Kill(entireProcessTree: true);
        }
        catch
        {
            // ignored
        }
    }
}