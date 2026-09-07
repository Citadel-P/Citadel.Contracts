using System.Formats.Tar;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Hosting.DockerClient.VolumeHelper;

public static partial class VolumeHelperCommand
{
    private const int TarBufferSize = 128 * 1024;

    public static async Task<int> RunAsync(
        string[] args,
        Stream stdout,
        TextWriter stderr,
        CancellationToken cancellationToken)
    {
        if (args.Length == 0)
        {
            await stderr.WriteLineAsync("Missing volume-helper command.");
            return 2;
        }

        try
        {
            if (OperatingSystem.IsLinux() && args[0] is "list" or "inspect" or "stream-file" or "stream-directory")
                return await RunLinuxAsync(args, stdout, stderr, cancellationToken);

            return args[0] switch
            {
                "idle" => await IdleAsync(cancellationToken),
                "list" => await ListAsync(args, stdout, stderr, cancellationToken),
                "inspect" => await InspectAsync(args, stdout, stderr, cancellationToken),
                "stream-file" => await StreamFileAsync(args, stdout, stderr, cancellationToken),
                "stream-directory" => await StreamDirectoryAsync(args, stdout, stderr, cancellationToken),
                _ => await UnknownCommandAsync(args[0], stderr)
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return 0;
        }
        catch (Exception ex)
        {
            await stderr.WriteLineAsync(ex.Message);
            return 2;
        }
    }

    private static async Task<int> IdleAsync(CancellationToken cancellationToken)
    {
        // The API caps downloads at 30 minutes. Exit even if Core disappears so
        // Docker AutoRemove can reap an otherwise orphaned read-only helper.
        await Task.Delay(TimeSpan.FromMinutes(31), cancellationToken);
        return 0;
    }

    private static async Task<int> UnknownCommandAsync(string command, TextWriter stderr)
    {
        await stderr.WriteLineAsync($"Unknown volume-helper command '{command}'.");
        return 2;
    }

    private static async Task<int> ListAsync(
        string[] args,
        Stream stdout,
        TextWriter stderr,
        CancellationToken cancellationToken)
    {
        var options = ParseOptions(args, startIndex: 1);
        if (!TryGetRequiredOption(options, "root", stderr, out var root)
            || !TryGetRequiredOption(options, "path", stderr, out var path))
        {
            return 2;
        }

        var maxEntries = GetIntOption(options, "max-entries", 1000);
        var maxPayloadBytes = GetIntOption(options, "max-payload-bytes", 1024 * 1024);

        var resolved = ResolvePath(root, path);
        if (!resolved.IsSuccess)
        {
            await WriteJsonAsync(
                stdout,
                new VolumeHelperListResponse(
                    Path: NormalizeApiPath(path),
                    Entries: [],
                    IsTruncated: false,
                    ErrorCode: resolved.ErrorCode,
                    ErrorMessage: resolved.ErrorMessage),
                cancellationToken);
            return 0;
        }

        var info = GetFileSystemInfo(resolved.PhysicalPath!);
        var entryType = GetEntryType(info);
        if (entryType == VolumeHelperEntryType.Symlink)
        {
            await WriteJsonAsync(
                stdout,
                new VolumeHelperListResponse(
                    Path: resolved.ApiPath!,
                    Entries: [],
                    IsTruncated: false,
                    ErrorCode: "VolumePathIsSymlink",
                    ErrorMessage: "Volume path is a symlink."),
                cancellationToken);
            return 0;
        }

        if (entryType != VolumeHelperEntryType.Directory)
        {
            await WriteJsonAsync(
                stdout,
                new VolumeHelperListResponse(
                    Path: resolved.ApiPath!,
                    Entries: [],
                    IsTruncated: false,
                    ErrorCode: "VolumePathIsNotDirectory",
                    ErrorMessage: "Volume path is not a directory."),
                cancellationToken);
            return 0;
        }

        var entries = new List<VolumeHelperEntry>(Math.Min(maxEntries, 128));
        var isTruncated = false;

        foreach (var child in new DirectoryInfo(resolved.PhysicalPath!).EnumerateFileSystemInfos())
        {
            if (entries.Count >= maxEntries)
            {
                isTruncated = true;
                break;
            }

            entries.Add(MapEntry(child, CombineApiPath(resolved.ApiPath!, child.Name)));
        }

        var response = new VolumeHelperListResponse(
            Path: resolved.ApiPath!,
            Entries: entries,
            IsTruncated: isTruncated);

        await using var buffer = new MemoryStream();
        await JsonSerializer.SerializeAsync(
            buffer,
            response,
            VolumeHelperCommandJsonContext.Default.VolumeHelperListResponse,
            cancellationToken);

        if (buffer.Length > maxPayloadBytes)
        {
            await WriteJsonAsync(
                stdout,
                new VolumeHelperListResponse(
                    Path: resolved.ApiPath!,
                    Entries: [],
                    IsTruncated: true,
                    ErrorCode: "VolumeDirectoryListingTooLarge",
                    ErrorMessage: "Volume directory listing is too large."),
                cancellationToken);
            return 0;
        }

        buffer.Position = 0;
        await buffer.CopyToAsync(stdout, cancellationToken);
        return 0;
    }

    private static async Task<int> InspectAsync(
        string[] args,
        Stream stdout,
        TextWriter stderr,
        CancellationToken cancellationToken)
    {
        var options = ParseOptions(args, startIndex: 1);
        if (!TryGetRequiredOption(options, "root", stderr, out var root)
            || !TryGetRequiredOption(options, "path", stderr, out var path))
        {
            return 2;
        }

        var resolved = ResolvePath(root, path);
        if (!resolved.IsSuccess)
        {
            await WriteJsonAsync(
                stdout,
                new VolumeHelperInspectResponse(
                    Exists: false,
                    Type: "other",
                    Size: null,
                    SafeFileName: SafeFileName(Path.GetFileName(path.TrimEnd('/')), fallback: "download"),
                    ErrorCode: resolved.ErrorCode,
                    ErrorMessage: resolved.ErrorMessage),
                cancellationToken);
            return 0;
        }

        var info = GetFileSystemInfo(resolved.PhysicalPath!);
        var type = GetEntryType(info);
        await WriteJsonAsync(
            stdout,
            new VolumeHelperInspectResponse(
                Exists: true,
                Type: ToWireValue(type),
                Size: type == VolumeHelperEntryType.File ? ((FileInfo)info).Length : null,
                SafeFileName: SafeFileName(info.Name, fallback: "download")),
            cancellationToken);

        return 0;
    }

    private static async Task<int> StreamFileAsync(
        string[] args,
        Stream stdout,
        TextWriter stderr,
        CancellationToken cancellationToken)
    {
        var options = ParseOptions(args, startIndex: 1);
        if (!TryGetRequiredOption(options, "root", stderr, out var root)
            || !TryGetRequiredOption(options, "path", stderr, out var path))
        {
            return 2;
        }

        var resolved = ResolvePath(root, path);
        if (!resolved.IsSuccess)
        {
            await stderr.WriteLineAsync(resolved.ErrorMessage);
            return 2;
        }

        var info = GetFileSystemInfo(resolved.PhysicalPath!);
        var type = GetEntryType(info);
        if (type != VolumeHelperEntryType.File)
        {
            await stderr.WriteLineAsync("Volume path is not a regular file.");
            return 2;
        }

        await using var input = new FileStream(
            info.FullName,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            TarBufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

        await input.CopyToAsync(stdout, cancellationToken);
        return 0;
    }

    private static async Task<int> StreamDirectoryAsync(
        string[] args,
        Stream stdout,
        TextWriter stderr,
        CancellationToken cancellationToken)
    {
        var options = ParseOptions(args, startIndex: 1);
        if (!TryGetRequiredOption(options, "root", stderr, out var root)
            || !TryGetRequiredOption(options, "path", stderr, out var path))
        {
            return 2;
        }

        var resolved = ResolvePath(root, path);
        if (!resolved.IsSuccess)
        {
            await stderr.WriteLineAsync(resolved.ErrorMessage);
            return 2;
        }

        var info = new DirectoryInfo(resolved.PhysicalPath!);
        if (GetEntryType(info) != VolumeHelperEntryType.Directory)
        {
            await stderr.WriteLineAsync("Volume path is not a directory.");
            return 2;
        }

        await using var writer = new TarWriter(stdout, leaveOpen: true);
        var rootName = SafeTarName(info.Name, fallback: "volume");
        await WriteDirectoryToTarAsync(writer, info, rootName, cancellationToken);
        return 0;
    }

    private static async Task WriteDirectoryToTarAsync(
        TarWriter writer,
        DirectoryInfo directory,
        string entryName,
        CancellationToken cancellationToken)
    {
        await writer.WriteEntryAsync(CreateDirectoryEntry(directory, entryName), cancellationToken);

        foreach (var child in directory.EnumerateFileSystemInfos())
        {
            var childEntryName = $"{entryName}/{SafeTarName(child.Name, fallback: "entry")}";
            switch (GetEntryType(child))
            {
                case VolumeHelperEntryType.Directory:
                    await WriteDirectoryToTarAsync(writer, new DirectoryInfo(child.FullName), childEntryName, cancellationToken);
                    break;
                case VolumeHelperEntryType.File:
                    await WriteFileToTarAsync(writer, new FileInfo(child.FullName), childEntryName, cancellationToken);
                    break;
                case VolumeHelperEntryType.Symlink:
                    await writer.WriteEntryAsync(CreateSymlinkEntry(child, childEntryName), cancellationToken);
                    break;
            }
        }
    }

    private static async Task WriteFileToTarAsync(
        TarWriter writer,
        FileInfo file,
        string entryName,
        CancellationToken cancellationToken)
    {
        await using var input = new FileStream(
            file.FullName,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            TarBufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

        var entry = new PaxTarEntry(TarEntryType.RegularFile, entryName)
        {
            DataStream = input,
            ModificationTime = file.LastWriteTimeUtc,
            Mode = UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead
        };

        await writer.WriteEntryAsync(entry, cancellationToken);
    }

    private static PaxTarEntry CreateDirectoryEntry(DirectoryInfo directory, string entryName)
        => new(TarEntryType.Directory, entryName.EndsWith('/') ? entryName : $"{entryName}/")
        {
            ModificationTime = directory.LastWriteTimeUtc,
            Mode =
                UnixFileMode.UserRead | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherExecute
        };

    private static PaxTarEntry CreateSymlinkEntry(FileSystemInfo info, string entryName)
        => new(TarEntryType.SymbolicLink, entryName)
        {
            LinkName = info.LinkTarget ?? string.Empty,
            ModificationTime = info.LastWriteTimeUtc,
            Mode = UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead
        };

    private static VolumeHelperEntry MapEntry(FileSystemInfo info, string path)
    {
        var type = GetEntryType(info);
        return new VolumeHelperEntry(
            Name: info.Name,
            Path: path,
            Type: ToWireValue(type),
            Size: type == VolumeHelperEntryType.File ? new FileInfo(info.FullName).Length : null,
            ModifiedAt: info.LastWriteTimeUtc,
            LinkTarget: type == VolumeHelperEntryType.Symlink ? info.LinkTarget : null);
    }

    private static FileSystemInfo GetFileSystemInfo(string path)
        => Directory.Exists(path)
            ? new DirectoryInfo(path)
            : new FileInfo(path);

    private static ResolvedVolumePath ResolvePath(string root, string apiPath)
    {
        if (string.IsNullOrWhiteSpace(root))
        {
            return ResolvedVolumePath.Failure(
                NormalizeApiPath(apiPath),
                "VolumePathInvalid",
                "Volume root is required.");
        }

        var normalizedApiPath = NormalizeApiPath(apiPath);
        var rootFullPath = Path.GetFullPath(root);

        if (!Directory.Exists(rootFullPath))
        {
            return ResolvedVolumePath.Failure(
                normalizedApiPath,
                "VolumePathNotFound",
                "Volume root does not exist.");
        }

        if (normalizedApiPath == "/")
            return ResolvedVolumePath.Success(rootFullPath, normalizedApiPath);

        var current = rootFullPath;
        var segments = normalizedApiPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < segments.Length; i++)
        {
            var segment = segments[i];
            var parent = new DirectoryInfo(current);
            var next = parent.EnumerateFileSystemInfos()
                .FirstOrDefault(entry => string.Equals(entry.Name, segment, StringComparison.Ordinal));

            if (next is null)
            {
                return ResolvedVolumePath.Failure(
                    normalizedApiPath,
                    "VolumePathNotFound",
                    "Volume path does not exist.");
            }

            var type = GetEntryType(next);
            if (type == VolumeHelperEntryType.Symlink)
            {
                return ResolvedVolumePath.Failure(
                    normalizedApiPath,
                    "VolumePathIsSymlink",
                    "Volume path is a symlink.");
            }

            if (i < segments.Length - 1 && type != VolumeHelperEntryType.Directory)
            {
                return ResolvedVolumePath.Failure(
                    normalizedApiPath,
                    "VolumePathNotFound",
                    "Volume path does not exist.");
            }

            current = next.FullName;
        }

        var fullPath = Path.GetFullPath(current);
        if (!IsUnderRoot(rootFullPath, fullPath))
        {
            return ResolvedVolumePath.Failure(
                normalizedApiPath,
                "VolumePathInvalid",
                "Volume path escapes the volume root.");
        }

        return ResolvedVolumePath.Success(fullPath, normalizedApiPath);
    }

    private static bool IsUnderRoot(string rootFullPath, string candidateFullPath)
    {
        var root = Path.EndsInDirectorySeparator(rootFullPath)
            ? rootFullPath
            : rootFullPath + Path.DirectorySeparatorChar;

        return string.Equals(rootFullPath, candidateFullPath, StringComparison.Ordinal)
               || candidateFullPath.StartsWith(root, StringComparison.Ordinal);
    }

    private static VolumeHelperEntryType GetEntryType(FileSystemInfo info)
    {
        if ((info.Attributes & FileAttributes.ReparsePoint) != 0 || info.LinkTarget is not null)
            return VolumeHelperEntryType.Symlink;

        if ((info.Attributes & FileAttributes.Directory) != 0)
            return VolumeHelperEntryType.Directory;

        if ((info.Attributes & FileAttributes.Normal) != 0
            || info is FileInfo
            || (info.Attributes & FileAttributes.Archive) != 0)
        {
            return VolumeHelperEntryType.File;
        }

        return VolumeHelperEntryType.Other;
    }

    private static string NormalizeApiPath(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value == "/")
            return "/";

        var normalized = value.Trim();
        if (!normalized.StartsWith('/'))
            normalized = "/" + normalized;

        return normalized.TrimEnd('/');
    }

    private static string CombineApiPath(string parent, string name)
        => parent == "/" ? $"/{name}" : $"{parent}/{name}";

    private static string ToWireValue(VolumeHelperEntryType type)
        => type switch
        {
            VolumeHelperEntryType.Directory => "directory",
            VolumeHelperEntryType.File => "file",
            VolumeHelperEntryType.Symlink => "symlink",
            _ => "other"
        };

    private static Dictionary<string, string> ParseOptions(string[] args, int startIndex)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = startIndex; i < args.Length; i++)
        {
            var arg = args[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal) || i + 1 >= args.Length)
                continue;

            result[arg[2..]] = args[++i];
        }

        return result;
    }

    private static bool TryGetRequiredOption(
        IReadOnlyDictionary<string, string> options,
        string name,
        TextWriter stderr,
        out string value)
    {
        if (options.TryGetValue(name, out value!) && !string.IsNullOrWhiteSpace(value))
            return true;

        stderr.WriteLine($"Missing required option --{name}.");
        value = string.Empty;
        return false;
    }

    private static int GetIntOption(
        IReadOnlyDictionary<string, string> options,
        string name,
        int fallback)
        => options.TryGetValue(name, out var value) && int.TryParse(value, out var parsed) && parsed > 0
            ? parsed
            : fallback;

    private static string SafeFileName(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
            return fallback;

        Span<char> chars = value.Length <= 256
            ? stackalloc char[value.Length]
            : new char[value.Length];

        var length = 0;
        foreach (var ch in value)
        {
            chars[length++] = ch switch
            {
                '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|' => '_',
                _ when char.IsControl(ch) => '_',
                _ => ch
            };
        }

        var safe = new string(chars[..length]).Trim();
        return string.IsNullOrWhiteSpace(safe) ? fallback : safe;
    }

    private static string SafeTarName(string? value, string fallback)
        => SafeFileName(value, fallback).Replace('\\', '_').Replace('/', '_');

    private static Task WriteJsonAsync<T>(
        Stream stdout,
        T response,
        JsonTypeInfo<T> typeInfo,
        CancellationToken cancellationToken)
        => JsonSerializer.SerializeAsync(stdout, response, typeInfo, cancellationToken);

    private static Task WriteJsonAsync(
        Stream stdout,
        VolumeHelperListResponse response,
        CancellationToken cancellationToken)
        => WriteJsonAsync(stdout, response, VolumeHelperCommandJsonContext.Default.VolumeHelperListResponse, cancellationToken);

    private static Task WriteJsonAsync(
        Stream stdout,
        VolumeHelperInspectResponse response,
        CancellationToken cancellationToken)
        => WriteJsonAsync(stdout, response, VolumeHelperCommandJsonContext.Default.VolumeHelperInspectResponse, cancellationToken);

    private sealed record ResolvedVolumePath(
        bool IsSuccess,
        string? PhysicalPath,
        string? ApiPath,
        string? ErrorCode,
        string? ErrorMessage)
    {
        public static ResolvedVolumePath Success(string physicalPath, string apiPath)
            => new(true, physicalPath, apiPath, null, null);

        public static ResolvedVolumePath Failure(string apiPath, string errorCode, string errorMessage)
            => new(false, null, apiPath, errorCode, errorMessage);
    }

    private enum VolumeHelperEntryType
    {
        Directory,
        File,
        Symlink,
        Other
    }
}

public sealed record VolumeHelperListResponse(
    string Path,
    IReadOnlyList<VolumeHelperEntry> Entries,
    bool IsTruncated,
    string? ErrorCode = null,
    string? ErrorMessage = null);

public sealed record VolumeHelperInspectResponse(
    bool Exists,
    string Type,
    long? Size,
    string SafeFileName,
    string? ErrorCode = null,
    string? ErrorMessage = null);

public sealed record VolumeHelperEntry(
    string Name,
    string Path,
    string Type,
    long? Size,
    DateTimeOffset? ModifiedAt,
    string? LinkTarget);

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Default)]
[JsonSerializable(typeof(VolumeHelperListResponse))]
[JsonSerializable(typeof(VolumeHelperInspectResponse))]
internal partial class VolumeHelperCommandJsonContext : JsonSerializerContext
{
}
