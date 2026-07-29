using Hosting.DockerClient.Services;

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

    private static ProcessCommand SleepCommand()
        => OperatingSystem.IsWindows()
            ? new ProcessCommand("powershell.exe", ["-NoProfile", "-Command", "Start-Sleep -Seconds 10"])
            : new ProcessCommand("/bin/sh", ["-c", "sleep 10"]);

    private sealed record ProcessCommand(string FileName, IReadOnlyList<string> Arguments);
}
