using Hosting.DockerClient.Services;
using System.Diagnostics;

namespace Tests.Unit.DockerClient;

public sealed class CommandExecutorTests
{
    [Fact]
    public async Task ExecuteBoundedAsync_Should_Preserve_Null_Bytes()
    {
        var executor = new CommandExecutor();
        var command = BinaryOutputCommand();

        var result = await executor.ExecuteBoundedAsync(
            command.FileName,
            command.Arguments,
            maximumStandardOutputBytes: 16,
            maximumStandardErrorBytes: 1024,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess, result.StandardError);
        Assert.False(result.StandardOutputTruncated);
        Assert.Equal(new byte[] { (byte)'A', 0, (byte)'B' }, result.StandardOutput.ToArray());
    }

    [Fact]
    public async Task ExecuteBoundedAsync_Should_Cap_Standard_Output()
    {
        var executor = new CommandExecutor();
        var command = LargeOutputCommand();

        var result = await executor.ExecuteBoundedAsync(
            command.FileName,
            command.Arguments,
            maximumStandardOutputBytes: 128,
            maximumStandardErrorBytes: 1024,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.StandardOutputTruncated);
        Assert.Equal(128, result.StandardOutput.Length);
    }

    [Fact]
    public async Task ExecuteAsync_Should_Cap_Standard_Output_While_Draining_Process()
    {
        var executor = new CommandExecutor();
        var command = LargeCapturedOutputCommand();

        var result = await executor.ExecuteAsync(
            command.FileName,
            command.Arguments,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess, result.StandardError);
        Assert.True(result.StandardOutputTruncated);
        Assert.Equal(CommandExecutor.MaximumCapturedStandardOutputBytes, result.StandardOutput.Length);
    }

    [Fact]
    public async Task ExecuteBoundedAsync_Should_Propagate_Caller_Cancellation()
    {
        var executor = new CommandExecutor();
        var command = SleepCommand();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(150));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            executor.ExecuteBoundedAsync(
                command.FileName,
                command.Arguments,
                maximumStandardOutputBytes: 128,
                maximumStandardErrorBytes: 1024,
                cancellationToken: cancellation.Token));
    }

    [Fact]
    public async Task ExecuteAsync_Should_Kill_Process_Tree_And_Propagate_Caller_Cancellation()
    {
        var executor = new CommandExecutor();
        var pidFile = Path.Combine(Path.GetTempPath(), $"citadel-command-pids-{Guid.NewGuid():N}.txt");
        var command = ProcessTreeCommand(pidFile);
        using var cancellation = new CancellationTokenSource();

        try
        {
            var execution = executor.ExecuteAsync(
                command.FileName,
                command.Arguments,
                cancellationToken: cancellation.Token);

            await WaitForFileAsync(pidFile, TimeSpan.FromSeconds(10));
            var processIds = (await File.ReadAllTextAsync(pidFile))
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(int.Parse)
                .ToArray();

            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => execution);

            foreach (var processId in processIds)
                await AssertProcessExitedAsync(processId);
        }
        finally
        {
            File.Delete(pidFile);
        }
    }

    [Fact]
    public async Task ExecuteAsync_ShouldNotRetry_ArbitrarySideEffectingCommand()
    {
        var executor = new CommandExecutor();
        var markerFile = Path.Combine(Path.GetTempPath(), $"citadel-command-attempts-{Guid.NewGuid():N}.txt");
        var command = SideEffectingFailureCommand(markerFile);

        try
        {
            var result = await executor.ExecuteAsync(
                command.FileName,
                command.Arguments,
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.False(result.IsSuccess);
            Assert.Single(await File.ReadAllLinesAsync(markerFile, TestContext.Current.CancellationToken));
        }
        finally
        {
            File.Delete(markerFile);
        }
    }

    private static ProcessCommand BinaryOutputCommand()
        => OperatingSystem.IsWindows()
            ? new ProcessCommand(
                "powershell.exe",
                [
                    "-NoProfile",
                    "-Command",
                    "$b=[byte[]](65,0,66);[Console]::OpenStandardOutput().Write($b,0,$b.Length)"
                ])
            : new ProcessCommand("/bin/sh", ["-c", "printf 'A\\000B'"]);

    private static ProcessCommand LargeOutputCommand()
        => OperatingSystem.IsWindows()
            ? new ProcessCommand(
                "powershell.exe",
                [
                    "-NoProfile",
                    "-Command",
                    "$b=New-Object byte[] 4096;[Console]::OpenStandardOutput().Write($b,0,$b.Length)"
                ])
            : new ProcessCommand("/bin/sh", ["-c", "dd if=/dev/zero bs=4096 count=1 2>/dev/null"]);

    private static ProcessCommand LargeCapturedOutputCommand()
    {
        var byteCount = CommandExecutor.MaximumCapturedStandardOutputBytes + 4096;
        return OperatingSystem.IsWindows()
            ? new ProcessCommand(
                "powershell.exe",
                [
                    "-NoProfile",
                    "-Command",
                    $"$b=New-Object byte[] {byteCount};[Console]::OpenStandardOutput().Write($b,0,$b.Length)"
                ])
            : new ProcessCommand(
                "/bin/sh",
                ["-c", $"dd if=/dev/zero bs={byteCount} count=1 2>/dev/null"]);
    }

    private static ProcessCommand SleepCommand()
        => OperatingSystem.IsWindows()
            ? new ProcessCommand("powershell.exe", ["-NoProfile", "-Command", "Start-Sleep -Seconds 10"])
            : new ProcessCommand("/bin/sh", ["-c", "sleep 10"]);

    private static ProcessCommand SideEffectingFailureCommand(string markerFile)
    {
        if (OperatingSystem.IsWindows())
        {
            var escapedPath = markerFile.Replace("'", "''", StringComparison.Ordinal);
            return new ProcessCommand(
                "powershell.exe",
                [
                    "-NoProfile",
                    "-Command",
                    $"Add-Content -LiteralPath '{escapedPath}' -Value attempt; [Console]::Error.WriteLine('network failure'); exit 1"
                ]);
        }

        var shellPath = markerFile.Replace("'", "'\"'\"'", StringComparison.Ordinal);
        return new ProcessCommand(
            "/bin/sh",
            ["-c", $"printf 'attempt\\n' >> '{shellPath}'; printf 'network failure\\n' >&2; exit 1"]);
    }

    private static ProcessCommand ProcessTreeCommand(string pidFile)
    {
        if (OperatingSystem.IsWindows())
        {
            var escapedPath = pidFile.Replace("'", "''", StringComparison.Ordinal);
            return new ProcessCommand(
                "powershell.exe",
                [
                    "-NoProfile",
                    "-Command",
                    "$child=Start-Process powershell.exe -ArgumentList '-NoProfile','-Command','Start-Sleep -Seconds 30' -PassThru -WindowStyle Hidden; " +
                    $"Set-Content -LiteralPath '{escapedPath}' -Value \"$PID,$($child.Id)\"; Wait-Process -Id $child.Id"
                ]);
        }

        var shellPath = pidFile.Replace("'", "'\"'\"'", StringComparison.Ordinal);
        return new ProcessCommand(
            "/bin/sh",
            ["-c", $"sleep 30 & child=$!; printf '%s,%s' $$ $child > '{shellPath}'; wait $child"]);
    }

    private static async Task WaitForFileAsync(string path, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!File.Exists(path) && DateTime.UtcNow < deadline)
            await Task.Delay(25);
        Assert.True(File.Exists(path), $"The child process did not create '{path}'.");
    }

    private static async Task AssertProcessExitedAsync(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(process.HasExited);
        }
        catch (ArgumentException)
        {
            // The process has already exited and been reaped.
        }
    }

    private sealed record ProcessCommand(string FileName, IReadOnlyList<string> Arguments);
}
