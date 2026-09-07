using Microsoft.Win32.SafeHandles;
using System.Formats.Tar;
using System.Runtime.InteropServices;
using System.Text;

namespace Hosting.DockerClient.VolumeHelper;

public static partial class VolumeHelperCommand
{
    // Pin each directory before opening its children. Checking a string path and
    // reopening it later would allow a concurrently replaced symlink to escape.
    private static async Task<int> RunLinuxAsync(string[] args, Stream stdout, TextWriter stderr, CancellationToken cancellationToken)
    {
        var options = ParseOptions(args, 1);
        if (!TryGetRequiredOption(options, "root", stderr, out var root)
            || !TryGetRequiredOption(options, "path", stderr, out var path)) return 2;
        var apiPath = NormalizeApiPath(path);
        try
        {
            using var entry = LinuxEntry.OpenPath(root, apiPath);
            switch (args[0])
            {
                case "inspect":
                    await WriteJsonAsync(stdout, new VolumeHelperInspectResponse(true, entry.Type,
                        entry.Type == "file" ? entry.Size : null, SafeFileName(entry.Name, "download")), cancellationToken);
                    return 0;
                case "list":
                    if (entry.Type != "directory") throw new LinuxPathException("VolumePathIsNotDirectory");
                    var maximum = Math.Min(GetIntOption(options, "max-entries", 1000), 1000);
                    var entries = new List<VolumeHelperEntry>(Math.Min(maximum, 128));
                    var truncated = false;
                    foreach (var name in entry.Children())
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (entries.Count >= maximum) { truncated = true; break; }
                        var metadata = entry.StatChild(name);
                        var type = LinuxEntry.EntryType(metadata.Mode);
                        entries.Add(new(name, CombineApiPath(apiPath, name), type,
                            type == "file" ? checked((long)metadata.Size) : null,
                            LinuxEntry.Modified(metadata), type == "symlink" ? entry.ReadLink(name) : null));
                    }
                    var response = new VolumeHelperListResponse(apiPath, entries, truncated);
                    await using (var buffer = new MemoryStream())
                    {
                        await WriteJsonAsync(buffer, response, cancellationToken);
                        if (buffer.Length > Math.Min(GetIntOption(options, "max-payload-bytes", 1024 * 1024), 1024 * 1024))
                            throw new LinuxPathException("VolumeDirectoryListingTooLarge");
                        buffer.Position = 0;
                        await buffer.CopyToAsync(stdout, cancellationToken);
                    }
                    return 0;
                case "stream-file":
                    if (entry.Type != "file") throw new LinuxPathException("VolumePathIsNotFile");
                    await using (var input = entry.Stream()) await input.CopyToAsync(stdout, cancellationToken);
                    return 0;
                case "stream-directory":
                    if (entry.Type != "directory") throw new LinuxPathException("VolumePathIsNotDirectory");
                    await using (var writer = new TarWriter(stdout, leaveOpen: true))
                    {
                        var budget = new LinuxArchiveBudget();
                        await WriteLinuxDirectoryAsync(writer, entry, SafeTarName(entry.Name, "volume"), 0, budget, cancellationToken);
                    }
                    return 0;
                default: return 2;
            }
        }
        catch (LinuxPathException error) when (args[0] is "list" or "inspect")
        {
            if (args[0] == "list")
                await WriteJsonAsync(stdout, new VolumeHelperListResponse(apiPath, [], false, error.Code, error.Message), cancellationToken);
            else
                await WriteJsonAsync(stdout, new VolumeHelperInspectResponse(false, "other", null, SafeFileName(Path.GetFileName(path), "download"), error.Code, error.Message), cancellationToken);
            return 0;
        }
    }

    private sealed class LinuxArchiveBudget { public int Remaining = 100_000; }

    private static async Task WriteLinuxDirectoryAsync(TarWriter writer, LinuxEntry directory, string path, int depth, LinuxArchiveBudget budget, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (depth > 128 || --budget.Remaining < 0) throw new IOException("Volume archive exceeds its entry or depth limit.");
        await writer.WriteEntryAsync(new PaxTarEntry(TarEntryType.Directory, path + "/")
        { ModificationTime = directory.ModifiedAt, Mode = UnixFileMode.UserRead | UnixFileMode.UserExecute }, cancellationToken);
        foreach (var name in directory.Children())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var childPath = path + "/" + SafeTarName(name, "entry");
            var metadata = directory.StatChild(name);
            if (LinuxEntry.EntryType(metadata.Mode) == "symlink")
            {
                if (--budget.Remaining < 0) throw new IOException("Volume archive exceeds its entry limit.");
                await writer.WriteEntryAsync(new PaxTarEntry(TarEntryType.SymbolicLink, childPath)
                { LinkName = directory.ReadLink(name), ModificationTime = LinuxEntry.Modified(metadata) }, cancellationToken);
                continue;
            }
            // Open nonblocking and inspect the opened descriptor: a FIFO/device
            // substituted after enumeration must not block or be read as a file.
            using var child = directory.OpenChild(name);
            if (child.Type == "directory")
                await WriteLinuxDirectoryAsync(writer, child, childPath, depth + 1, budget, cancellationToken);
            else if (child.Type == "file")
            {
                if (--budget.Remaining < 0) throw new IOException("Volume archive exceeds its entry limit.");
                await using var input = child.Stream();
                await writer.WriteEntryAsync(new PaxTarEntry(TarEntryType.RegularFile, childPath)
                { DataStream = input, ModificationTime = child.ModifiedAt, Mode = UnixFileMode.UserRead }, cancellationToken);
            }
        }
    }

    private sealed class LinuxPathException(string code) : IOException(code)
    {
        public string Code { get; } = code;
    }

    private sealed class LinuxEntry : IDisposable
    {
        // Linux flags have the same values on the supported amd64/arm64 images.
        private const int NoFollow = 0x20000, CloseOnExec = 0x80000, NonBlock = 0x800, DirectoryFlag = 0x10000;
        private readonly SafeFileHandle handle;
        private readonly LinuxStat metadata;
        public string Name { get; }
        public string Type => EntryType(metadata.Mode);
        public long Size => checked((long)metadata.Size);
        public DateTimeOffset ModifiedAt => Modified(metadata);
        private int Fd => handle.DangerousGetHandle().ToInt32();

        private LinuxEntry(int fd, string name)
        {
            if (fd < 0) ThrowPathError();
            handle = new SafeFileHandle(fd, ownsHandle: true);
            Name = name;
            try
            {
                if (NativeStat(fd, "", 0x1000, 0x7ff, out metadata) != 0) ThrowPathError();
                if (Type is not ("file" or "directory")) throw new LinuxPathException("VolumePathUnsupported");
            }
            catch { handle.Dispose(); throw; }
        }
        public static LinuxEntry OpenPath(string root, string path)
        {
            var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (path.Length > 4096 || path.Contains('\\') || path.Any(char.IsControl) || segments.Any(segment => segment is "." or ".."))
                throw new LinuxPathException("VolumePathInvalid");
            var current = new LinuxEntry(NativeOpen(-100, Path.GetFullPath(root), NoFollow | CloseOnExec | DirectoryFlag), Path.GetFileName(root.TrimEnd('/')));
            try
            {
                foreach (var segment in segments)
                {
                    var child = current.OpenChild(segment);
                    current.Dispose();
                    current = child;
                }
                return current;
            }
            catch { current.Dispose(); throw; }
        }
        public LinuxEntry OpenChild(string name)
        {
            if (Type != "directory") throw new LinuxPathException("VolumePathIsNotDirectory");
            var fd = NativeOpen(Fd, name, NoFollow | CloseOnExec | NonBlock);
            GC.KeepAlive(this);
            return new LinuxEntry(fd, name);
        }
        public IEnumerable<string> Children() => System.IO.Directory.EnumerateFileSystemEntries($"/proc/self/fd/{Fd}").Select(path => Path.GetFileName(path)!);
        public LinuxStat StatChild(string name)
        {
            var result = NativeStat(Fd, name, 0x100, 0x7ff, out var value);
            GC.KeepAlive(this);
            if (result != 0) ThrowPathError();
            return value;
        }
        public string ReadLink(string name)
        {
            var buffer = new byte[4096];
            var count = NativeReadLink(Fd, name, buffer, (nuint)buffer.Length);
            GC.KeepAlive(this);
            if (count < 0 || count == buffer.Length) throw new LinuxPathException("VolumePathInvalid");
            return Encoding.UTF8.GetString(buffer, 0, (int)count);
        }
        public FileStream Stream() => new(handle, FileAccess.Read, TarBufferSize, isAsync: false);
        public void Dispose() => handle.Dispose();
        public static DateTimeOffset Modified(LinuxStat value) => DateTimeOffset.FromUnixTimeSeconds(value.ModifiedSeconds).AddTicks(value.ModifiedNanoseconds / 100);
        public static string EntryType(ushort mode) => (mode & 0xf000) switch { 0x8000 => "file", 0x4000 => "directory", 0xa000 => "symlink", _ => "other" };
        private static void ThrowPathError() => throw new LinuxPathException(Marshal.GetLastPInvokeError() switch
        { 2 => "VolumePathNotFound", 40 => "VolumePathIsSymlink", 20 => "VolumePathIsNotDirectory", _ => "VolumePathUnavailable" });
    }

    // statx is architecture-independent; unlike struct stat it has a fixed ABI.
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct LinuxStat
    {
        [FieldOffset(28)] public ushort Mode;
        [FieldOffset(40)] public ulong Size;
        [FieldOffset(112)] public long ModifiedSeconds;
        [FieldOffset(120)] public uint ModifiedNanoseconds;
    }
    [DllImport("libc", EntryPoint = "openat", SetLastError = true)]
    private static extern int NativeOpen(int directory, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);
    [DllImport("libc", EntryPoint = "statx", SetLastError = true)]
    private static extern int NativeStat(int directory, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags, uint mask, out LinuxStat value);
    [DllImport("libc", EntryPoint = "readlinkat", SetLastError = true)]
    private static extern nint NativeReadLink(int directory, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, [Out] byte[] buffer, nuint length);
}
