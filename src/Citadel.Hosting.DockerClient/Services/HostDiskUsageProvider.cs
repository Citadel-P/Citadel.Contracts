using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;

namespace Hosting.DockerClient.Services;

internal interface IHostDiskUsageProvider
{
    HostDiskUsage? Read(string? dockerRootDirectory);
}

internal readonly record struct HostDiskUsage(
    long UsedBytes,
    long TotalBytes,
    double UsagePercent);

internal sealed partial class HostDiskUsageProvider : IHostDiskUsageProvider
{
    internal const string HostRootEnvironmentVariable = "CITADEL_HOST_ROOT";
    internal const string DefaultHostRoot = "/host";

    private const int AvailabilityUnknown = 0;
    private const int AvailabilityAvailable = 1;
    private const int AvailabilityUnavailable = 2;

    private readonly ILogger<HostDiskUsageProvider> _logger;
    private readonly string _hostRoot;
    private int _availability;

    public HostDiskUsageProvider(ILogger<HostDiskUsageProvider> logger)
        : this(
            logger,
            Environment.GetEnvironmentVariable(HostRootEnvironmentVariable) ?? DefaultHostRoot)
    {
    }

    internal HostDiskUsageProvider(ILogger<HostDiskUsageProvider> logger, string hostRoot)
    {
        _logger = logger;
        _hostRoot = hostRoot;
    }

    public HostDiskUsage? Read(string? dockerRootDirectory)
    {
        try
        {
            return ReadCore(dockerRootDirectory);
        }
        catch (Exception ex)
        {
            MarkUnavailable($"collection failed with {ex.GetType().Name}");
            return null;
        }
    }

    private HostDiskUsage? ReadCore(string? dockerRootDirectory)
    {
        if (!OperatingSystem.IsLinux())
        {
            MarkUnavailable("host disk collection is supported only on Linux");
            return null;
        }

        if (!TryResolveHostPath(_hostRoot, dockerRootDirectory, out var probePath))
        {
            MarkUnavailable("the Docker data root could not be resolved under the configured host root");
            return null;
        }

        if (NativeMethods.StatVfs(probePath, out var stat) != 0)
        {
            MarkUnavailable($"statvfs failed with errno {Marshal.GetLastPInvokeError()}");
            return null;
        }

        if (!TryCalculateUsage(
                stat.FragmentSize,
                stat.BlockSize,
                stat.Blocks,
                stat.BlocksFree,
                out var usage))
        {
            MarkUnavailable("filesystem capacity values were invalid or exceeded supported limits");
            return null;
        }

        MarkAvailable(dockerRootDirectory);
        return usage;
    }

    internal static bool TryResolveHostPath(
        string hostRoot,
        string? dockerRootDirectory,
        out string resolvedPath)
    {
        resolvedPath = string.Empty;

        if (string.IsNullOrWhiteSpace(hostRoot)
            || hostRoot.Contains('\0')
            || !Path.IsPathFullyQualified(hostRoot))
        {
            return false;
        }

        try
        {
            var normalizedHostRoot = Path.GetFullPath(hostRoot);

            if (string.IsNullOrWhiteSpace(dockerRootDirectory))
            {
                resolvedPath = normalizedHostRoot;
                return true;
            }

            if (dockerRootDirectory[0] != '/'
                || dockerRootDirectory.Contains('\0')
                || dockerRootDirectory.Contains('\\'))
            {
                return false;
            }

            var segments = dockerRootDirectory.Split(
                '/',
                StringSplitOptions.RemoveEmptyEntries);
            if (segments.Any(segment => segment is "." or ".."))
                return false;

            var relativeDockerRoot = segments.Length == 0
                ? string.Empty
                : Path.Combine(segments);
            var candidate = Path.GetFullPath(Path.Combine(normalizedHostRoot, relativeDockerRoot));
            var relativeCandidate = Path.GetRelativePath(normalizedHostRoot, candidate);

            if (Path.IsPathRooted(relativeCandidate)
                || relativeCandidate.Equals("..", StringComparison.Ordinal)
                || relativeCandidate.StartsWith(
                    $"..{Path.DirectorySeparatorChar}",
                    StringComparison.Ordinal))
            {
                return false;
            }

            resolvedPath = candidate;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
    }

    internal static bool TryCalculateUsage(
        ulong fragmentSize,
        ulong blockSize,
        ulong blocks,
        ulong blocksFree,
        out HostDiskUsage usage)
    {
        usage = default;
        var effectiveFragmentSize = fragmentSize == 0 ? blockSize : fragmentSize;

        if (effectiveFragmentSize == 0)
            return false;

        ulong totalBytes;
        ulong freeBytes;
        try
        {
            totalBytes = checked(blocks * effectiveFragmentSize);
            freeBytes = checked(blocksFree * effectiveFragmentSize);
        }
        catch (OverflowException)
        {
            return false;
        }

        if (totalBytes == 0
            || freeBytes > totalBytes
            || totalBytes > long.MaxValue)
        {
            return false;
        }

        var usedBytes = totalBytes - freeBytes;
        if (usedBytes > long.MaxValue)
            return false;

        var percent = Math.Clamp(usedBytes / (double)totalBytes * 100.0, 0.0, 100.0);
        usage = new HostDiskUsage((long)usedBytes, (long)totalBytes, percent);
        return true;
    }

    private void MarkAvailable(string? dockerRootDirectory)
    {
        var previous = Interlocked.Exchange(ref _availability, AvailabilityAvailable);
        if (previous == AvailabilityUnknown)
        {
            _logger.LogInformation(
                "Host disk metrics enabled for Docker data root {DockerRootDirectory}",
                dockerRootDirectory);
        }
        else if (previous == AvailabilityUnavailable)
        {
            _logger.LogInformation(
                "Host disk metrics recovered for Docker data root {DockerRootDirectory}",
                dockerRootDirectory);
        }
    }

    private void MarkUnavailable(string reason)
    {
        if (Interlocked.Exchange(ref _availability, AvailabilityUnavailable) == AvailabilityUnavailable)
            return;

        _logger.LogWarning(
            "Host disk metrics unavailable at {HostRoot}: {Reason}",
            _hostRoot,
            reason);
    }

    private static partial class NativeMethods
    {
        [LibraryImport(
            "libc",
            EntryPoint = "statvfs",
            SetLastError = true,
            StringMarshalling = StringMarshalling.Utf8)]
        internal static partial int StatVfs(string path, out StatVfsBuffer buffer);
    }

    [StructLayout(LayoutKind.Sequential, Size = 112)]
    private struct StatVfsBuffer
    {
        public ulong BlockSize;
        public ulong FragmentSize;
        public ulong Blocks;
        public ulong BlocksFree;
        public ulong BlocksAvailable;
        public ulong Files;
        public ulong FilesFree;
        public ulong FilesAvailable;
        public ulong FileSystemId;
        public ulong MountFlags;
        public ulong MaxFileNameLength;
    }
}
