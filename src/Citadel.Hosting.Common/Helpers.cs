using Google.Protobuf;
using Hosting.Common.Attributes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NSec.Cryptography;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;

namespace Hosting.Common;

public static class Helpers
{
    private static readonly Random Rng = new();
    private static readonly Lock JwtKeyLock = new();
    private static readonly Lock HubKeyLock = new();

    /// <summary>
    /// Gets the jwt signing key from the specified file
    /// </summary>
    /// <remarks>The jwt key is stored in the volume with no encryption</remarks>
    public static string GetJwtSecretFromFile(string jwtFilePath = Constants.JwtFilePath)
    {
        using (JwtKeyLock.EnterScope())
        {
            if (File.Exists(jwtFilePath))
                return File.ReadAllText(jwtFilePath);

            var directory = Path.GetDirectoryName(jwtFilePath);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            var jwtKey = CreateRandomKey();
            File.WriteAllText(jwtFilePath, jwtKey);
            return jwtKey;
        }
    }

    public static string GetSecretEncryptionKeyFromFile(string keyFilePath = Constants.SecretEncryptionKeyFilePath)
    {
        if (File.Exists(keyFilePath))
            return File.ReadAllText(keyFilePath).Trim();

        var directory = Path.GetDirectoryName(keyFilePath);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        var key = CreateRandomBase64Key(32);
        File.WriteAllText(keyFilePath, key);

        return key;
    }

    public static void InterlockedAdd(ref double location, double value)
    {
        long oldBits, newBits;
        do
        {
            oldBits = BitConverter.DoubleToInt64Bits(location);
            double oldVal = BitConverter.Int64BitsToDouble(oldBits);
            double newVal = oldVal + value;
            newBits = BitConverter.DoubleToInt64Bits(newVal);
        }
        while (Interlocked.CompareExchange(ref Unsafe.As<double, long>(ref location), newBits, oldBits) != oldBits);
    }

    public static string GetOrCreatePublicKey()
    {
        using (HubKeyLock.EnterScope())
        {
            EnsureHubKeyDirectory();

            if (!File.Exists(Constants.PublicKeyFile) || !File.Exists(Constants.PrivateKeyFile))
            {
                GenerateKeys();
            }

            var publicBytes = File.ReadAllBytes(Constants.PublicKeyFile);
            return Convert.ToBase64String(publicBytes);
        }
    }

    public static Key GetOrCreatePrivateKey()
    {
        using (HubKeyLock.EnterScope())
        {
            EnsureHubKeyDirectory();

            if (!File.Exists(Constants.PrivateKeyFile) || !File.Exists(Constants.PublicKeyFile))
            {
                GenerateKeys();
            }

            var privateBytes = File.ReadAllBytes(Constants.PrivateKeyFile);
            return Key.Import(SignatureAlgorithm.Ed25519, privateBytes, KeyBlobFormat.RawPrivateKey);
        }
    }

    public static string RotateHubKeyPair()
    {
        using (HubKeyLock.EnterScope())
        {
            EnsureHubKeyDirectory();
            GenerateKeys();

            var publicBytes = File.ReadAllBytes(Constants.PublicKeyFile);
            return Convert.ToBase64String(publicBytes);
        }
    }

    public static PublicKey LoadHubPublicKeyFromEnv(string envVarName = "HUB_PUBLIC_KEY")
    {
        var base64 = Environment.GetEnvironmentVariable(envVarName);
        if (string.IsNullOrWhiteSpace(base64))
            throw new InvalidOperationException($"Environment variable '{envVarName}' not set");

        var bytes = Convert.FromBase64String(base64);
        return PublicKey.Import(SignatureAlgorithm.Ed25519, bytes, KeyBlobFormat.RawPublicKey);
    }

    private static void GenerateKeys()
    {
        var algo = SignatureAlgorithm.Ed25519;
        var creationParams = new KeyCreationParameters
        {
            ExportPolicy = KeyExportPolicies.AllowPlaintextExport
        };

        using var key = new Key(algo, creationParams);

        var privateBytes = key.Export(KeyBlobFormat.RawPrivateKey);
        var publicBytes = key.Export(KeyBlobFormat.RawPublicKey);

        var privateTempFile = $"{Constants.PrivateKeyFile}.{Guid.NewGuid():N}.tmp";
        var publicTempFile = $"{Constants.PublicKeyFile}.{Guid.NewGuid():N}.tmp";

        File.WriteAllBytes(privateTempFile, privateBytes);
        File.WriteAllBytes(publicTempFile, publicBytes);

        File.Move(privateTempFile, Constants.PrivateKeyFile, true);
        File.Move(publicTempFile, Constants.PublicKeyFile, true);

        Console.WriteLine($"🔒 Keys generated:\n- Private: {Constants.PrivateKeyFile}\n- Public: {Constants.PublicKeyFile}");
    }

    private static void EnsureHubKeyDirectory()
    {
        var privateKeyDir = Path.GetDirectoryName(Constants.PrivateKeyFile);
        if (!string.IsNullOrWhiteSpace(privateKeyDir))
            Directory.CreateDirectory(privateKeyDir);

        var publicKeyDir = Path.GetDirectoryName(Constants.PublicKeyFile);
        if (!string.IsNullOrWhiteSpace(publicKeyDir))
            Directory.CreateDirectory(publicKeyDir);
    }

    private static string CreateRandomKey()
    {
        return CreateRandomBase64Key(94);
    }

    private static string CreateRandomBase64Key(int byteCount)
    {
        var salt = new byte[byteCount];

        using (var rng = RandomNumberGenerator.Create())
        {
            rng.GetBytes(salt);
        }
        return Convert.ToBase64String(salt);
    }

    public static BoundedChannelOptions ChannelDefaultOptions(
        int capacity = 100,
        bool singleWriter = true,
        bool singleReader = true,
        BoundedChannelFullMode boundedChannelFullMode = BoundedChannelFullMode.Wait)
    => new(capacity)
    {
        SingleWriter = singleWriter,
        SingleReader = singleReader,
        AllowSynchronousContinuations = false,
        FullMode = boundedChannelFullMode
    };

    public static async Task DelayWithJitterFor(
    Func<CancellationToken, Task> task,
    TimeSpan maxJitter = default,
    CancellationToken cancellationToken = default)
    {
        if (maxJitter == default)
            maxJitter = TimeSpan.FromMinutes(5);

        var jitter = TimeSpan.FromMilliseconds(Rng.NextInt64(0, (long)maxJitter.TotalMilliseconds));
        await Task.Delay(jitter, cancellationToken);
        await task(cancellationToken);
    }

    public static long ParseToUnixSeconds(ReadOnlySpan<char> input)
    {
        // yyyy-MM-ddTHH:mm:ss
        int year = int.Parse(input[..4]);
        int month = int.Parse(input.Slice(5, 2));
        int day = int.Parse(input.Slice(8, 2));
        int hour = int.Parse(input.Slice(11, 2));
        int minute = int.Parse(input.Slice(14, 2));
        int second = int.Parse(input.Slice(17, 2));

        var dto = new DateTimeOffset(year, month, day, hour, minute, second, TimeSpan.Zero);
        return dto.ToUnixTimeSeconds();
    }
    
    public static bool TrySplitImageTag(string imageTag, out string repository, out string tag)
    {
        repository = string.Empty;
        tag = string.Empty;

        if (string.IsNullOrWhiteSpace(imageTag) || imageTag.Contains('@'))
            return false;

        var lastSlashIndex = imageTag.LastIndexOf('/');
        var lastColonIndex = imageTag.LastIndexOf(':');

        if (lastColonIndex > lastSlashIndex)
        {
            repository = imageTag[..lastColonIndex];
            tag = imageTag[(lastColonIndex + 1)..];
        }
        else
        {
            repository = imageTag;
            tag = "latest";
        }

        return !string.IsNullOrWhiteSpace(repository) && !string.IsNullOrWhiteSpace(tag);
    }

    public static bool IsDesignTime()
    {
        var env = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
        if (string.Equals(env, "IntegrationTests", StringComparison.OrdinalIgnoreCase))
            return false;

        if (System.Diagnostics.Debugger.IsAttached) return false;

        var envVars = Environment.GetEnvironmentVariables();
        bool isSpawnedByMSBuild = envVars.Keys.Cast<string>().Any(k =>
            k.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase) ||
            k.StartsWith("MSBUILD", StringComparison.OrdinalIgnoreCase));

        if (isSpawnedByMSBuild) return true;

        var runningInContainer = string.Equals(
            Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"),
            "true",
            StringComparison.OrdinalIgnoreCase);

        if (runningInContainer) return false;

#if CITADEL_BUILD_TIME
    return true;
#else
        return false;
#endif
    }

    public static string? MaskValue(this string? value)
     => string.IsNullOrEmpty(value) ? null : new string('*', 16);

    public static async Task WriteResponse(HttpContext context, Exception ex, int statusCode, string? title = null)
    {
        if (statusCode == 499) return;

        context.Response.Clear();
        context.Response.StatusCode = statusCode;

        var problemDetailsService = context.RequestServices.GetRequiredService<IProblemDetailsService>();
        var problemDetails = new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails =
                {
                    Status = statusCode,
                    Title = title,
                    Detail = ex.Message,
                },
            Exception = ex
        };
        await problemDetailsService.WriteAsync(problemDetails);
    }

    public static class RequestSigning
    {
        private const int FixedSize = Constants.GrpcRequestMetadata.TimestampSize +
                                      Constants.GrpcRequestMetadata.NonceSize +
                                      Constants.GrpcRequestMetadata.Sha256Size;

        private static readonly ConcurrentDictionary<string, byte[]> MethodCache = new();

        public static byte[] BuildSignedPayload(
        long timestamp,
        ReadOnlySpan<byte> nonce,
        string method,
        ReadOnlySpan<byte> bodyHash)
        {
            byte[] methodBytes =
                MethodCache.GetOrAdd(
                    method,
                    static m => Encoding.UTF8.GetBytes(m));

            byte[] payload =
                GC.AllocateUninitializedArray<byte>(
                    FixedSize + methodBytes.Length);

            Span<byte> span = payload;

            BinaryPrimitives.WriteInt64LittleEndian(
                span[..8],
                timestamp);

            nonce.CopyTo(span.Slice(8, Constants.GrpcRequestMetadata.NonceSize));

            methodBytes.CopyTo(span.Slice(24, methodBytes.Length));

            bodyHash.CopyTo(span[(24 + methodBytes.Length)..]);

            return payload;
        }

        public static byte[] ComputeSha256(IMessage message)
        {
            using var sha = SHA256.Create();

            using var cryptoStream =
                new CryptoStream(Stream.Null, sha, CryptoStreamMode.Write);

            message.WriteTo(cryptoStream);

            cryptoStream.FlushFinalBlock();

            return sha.Hash!;
        }
    }

    public static string RemoveAnsiSequences(string input)
    {
        if (string.IsNullOrEmpty(input))
            return input;

        Span<char> buffer = input.Length <= 1024
            ? stackalloc char[input.Length]
            : new char[input.Length];

        int output = 0;

        for (int i = 0; i < input.Length; i++)
        {
            if (input[i] == '\u001B') // ESC
            {
                i++;

                if (i >= input.Length)
                    break;

                if (input[i] == '[')
                {
                    i++;

                    while (i < input.Length)
                    {
                        char c = input[i];

                        if ((c >= 'A' && c <= 'Z') ||
                            (c >= 'a' && c <= 'z'))
                        {
                            break;
                        }

                        i++;
                    }
                    continue;
                }
                continue;
            }
            buffer[output++] = input[i];
        }
        return new string(buffer[..output]);
    }

    public static readonly PermissionMetadata AdminPermissions =
            new(
                PermissionLevel.Read |
                PermissionLevel.Write |
                PermissionLevel.Execute,

                SpecificPermission.Logs |
                SpecificPermission.Inspect |
                SpecificPermission.Apply |
                SpecificPermission.Pull |
                SpecificPermission.Terminal |
                SpecificPermission.ResourceBindings |
                SpecificPermission.Releases |
                SpecificPermission.Restore |
                SpecificPermission.Browse |
                SpecificPermission.Download |
                SpecificPermission.ManageNodeAgents |
                SpecificPermission.Use |
                SpecificPermission.ManageCredentials);
}
