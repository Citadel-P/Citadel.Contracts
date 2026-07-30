using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Hosting.Common.Security;

public sealed class ServerCertificate : IDisposable
{
    private static readonly Oid ServerAuthenticationOid =
        new("1.3.6.1.5.5.7.3.1");

    private ServerCertificate(
        X509Certificate2 certificate,
        X509Certificate2Collection chain)
    {
        Certificate = certificate;
        Chain = chain;
    }

    public X509Certificate2 Certificate { get; }
    public X509Certificate2Collection Chain { get; }
    public bool ExpiresSoon =>
        Certificate.NotAfter.ToUniversalTime() <= DateTime.UtcNow.AddDays(30);

    public static ServerCertificate Load(
        string? certificatePathValue,
        string? privateKeyPathValue,
        IEnumerable<string>? expectedHosts = null)
    {
        var certificatePath = RequireFile(
            certificatePathValue,
            "Certificate path");
        var privateKeyPath = RequireFile(
            privateKeyPathValue,
            "Certificate private-key path");

        X509Certificate2? certificate = null;
        var chain = new X509Certificate2Collection();
        var loadedCertificates = new X509Certificate2Collection();
        try
        {
            certificate = UseServerCompatibleKeyStorage(
                X509Certificate2.CreateFromPemFile(
                    certificatePath,
                    privateKeyPath));
            loadedCertificates.ImportFromPemFile(certificatePath);

            foreach (var item in loadedCertificates)
            {
                if (string.Equals(
                        item.Thumbprint,
                        certificate.Thumbprint,
                        StringComparison.OrdinalIgnoreCase))
                {
                    if (!ReferenceEquals(item, certificate))
                    {
                        item.Dispose();
                    }

                    continue;
                }

                chain.Add(item);
            }

            loadedCertificates.Clear();
            Validate(certificate, expectedHosts);
            return new ServerCertificate(certificate, chain);
        }
        catch (Exception exception)
        {
            certificate?.Dispose();
            DisposeCertificates(chain);
            DisposeCertificates(loadedCertificates);
            if (exception is InvalidOperationException)
            {
                throw;
            }

            throw new InvalidOperationException(
                "The server certificate could not be loaded.",
                exception);
        }
    }

    public void Dispose()
    {
        Certificate.Dispose();
        DisposeCertificates(Chain);
    }

    private static void Validate(
        X509Certificate2 certificate,
        IEnumerable<string>? expectedHosts)
    {
        if (!certificate.HasPrivateKey)
        {
            throw new InvalidOperationException(
                "The server certificate does not contain a private key.");
        }

        var now = DateTime.UtcNow;
        if (certificate.NotBefore.ToUniversalTime() > now)
        {
            throw new InvalidOperationException(
                "The server certificate is not valid yet.");
        }

        if (certificate.NotAfter.ToUniversalTime() <= now)
        {
            throw new InvalidOperationException(
                "The server certificate has expired.");
        }

        var eku = certificate.Extensions
            .OfType<X509EnhancedKeyUsageExtension>()
            .FirstOrDefault();
        if (eku is not null
            && !eku.EnhancedKeyUsages
                .OfType<Oid>()
                .Any(oid => oid.Value == ServerAuthenticationOid.Value))
        {
            throw new InvalidOperationException(
                "The certificate is not valid for server authentication.");
        }

        foreach (var host in expectedHosts
                     ?.Distinct(StringComparer.OrdinalIgnoreCase)
                 ?? [])
        {
            if (!certificate.MatchesHostname(
                    host,
                    allowWildcards: true,
                    allowCommonName: false))
            {
                throw new InvalidOperationException(
                    $"The server certificate does not contain a subject alternative name for '{host}'.");
            }
        }
    }

    private static X509Certificate2 UseServerCompatibleKeyStorage(
        X509Certificate2 certificate)
    {
        if (!OperatingSystem.IsWindows())
        {
            return certificate;
        }

        try
        {
            return X509CertificateLoader.LoadPkcs12(
                certificate.Export(X509ContentType.Pkcs12),
                password: null,
                X509KeyStorageFlags.DefaultKeySet);
        }
        finally
        {
            certificate.Dispose();
        }
    }

    private static string RequireFile(string? value, string settingName)
    {
        var path = Normalize(value);
        if (path is null)
        {
            throw new InvalidOperationException($"{settingName} is required.");
        }

        if (!File.Exists(path))
        {
            throw new InvalidOperationException(
                $"{settingName} does not reference a readable file.");
        }

        return path;
    }

    private static string? Normalize(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static void DisposeCertificates(
        X509Certificate2Collection certificates)
    {
        foreach (var certificate in certificates)
        {
            certificate.Dispose();
        }
    }
}

public sealed class CertificateTrust : IDisposable
{
    private static readonly Oid ServerAuthenticationOid =
        new("1.3.6.1.5.5.7.3.1");
    private readonly X509Certificate2Collection certificates = [];

    private CertificateTrust()
    {
    }

    public static bool IsValid(string? path)
    {
        try
        {
            using var trust = Load(path);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static CertificateTrust Load(string? path)
    {
        var trust = new CertificateTrust();
        if (string.IsNullOrWhiteSpace(path))
        {
            return trust;
        }

        try
        {
            trust.certificates.ImportFromPemFile(path);
            if (trust.certificates.Count == 0
                || trust.certificates
                    .OfType<X509Certificate2>()
                    .Any(certificate => !IsCertificateAuthority(certificate)))
            {
                throw new InvalidOperationException(
                    "The CA bundle must contain only CA certificates.");
            }

            return trust;
        }
        catch (Exception exception)
        {
            trust.Dispose();
            if (exception is InvalidOperationException)
            {
                throw;
            }

            throw new InvalidOperationException(
                "The CA bundle does not contain valid PEM certificates.",
                exception);
        }
    }

    public void Configure(SocketsHttpHandler handler)
    {
        if (certificates.Count > 0)
        {
            handler.SslOptions.RemoteCertificateValidationCallback = Validate;
        }
    }

    public bool Validate(
        object sender,
        X509Certificate? certificate,
        X509Chain? presentedChain,
        SslPolicyErrors errors)
    {
        _ = sender;
        if (certificate is null
            || errors.HasFlag(SslPolicyErrors.RemoteCertificateNotAvailable)
            || errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch))
        {
            return false;
        }

        if (errors == SslPolicyErrors.None)
        {
            return true;
        }

        using var leaf = X509CertificateLoader.LoadCertificate(
            certificate.GetRawCertData());
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.ApplicationPolicy.Add(ServerAuthenticationOid);

        foreach (var trustedCertificate in certificates)
        {
            if (string.Equals(
                    trustedCertificate.Subject,
                    trustedCertificate.Issuer,
                    StringComparison.OrdinalIgnoreCase))
            {
                chain.ChainPolicy.CustomTrustStore.Add(trustedCertificate);
            }
            else
            {
                chain.ChainPolicy.ExtraStore.Add(trustedCertificate);
            }
        }

        if (presentedChain is not null)
        {
            foreach (var element in presentedChain.ChainElements)
            {
                var presentedCertificate = element.Certificate;
                if (!CertificatesMatch(presentedCertificate, leaf)
                    && !certificates
                        .OfType<X509Certificate2>()
                        .Any(trusted => CertificatesMatch(
                            presentedCertificate,
                            trusted)))
                {
                    chain.ChainPolicy.ExtraStore.Add(presentedCertificate);
                }
            }
        }

        return chain.ChainPolicy.CustomTrustStore.Count > 0
               && chain.Build(leaf);
    }

    public void Dispose()
    {
        foreach (var certificate in certificates)
        {
            certificate.Dispose();
        }
    }

    private static bool CertificatesMatch(
        X509Certificate2 left,
        X509Certificate2 right) =>
        string.Equals(
            left.Thumbprint,
            right.Thumbprint,
            StringComparison.OrdinalIgnoreCase);

    private static bool IsCertificateAuthority(
        X509Certificate2 certificate) =>
        certificate.Extensions
            .OfType<X509BasicConstraintsExtension>()
            .Any(extension => extension.CertificateAuthority);
}
