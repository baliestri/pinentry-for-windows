// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using PinentryForWindows.Cli.Terminal;
using PinentryForWindows.Contracts.Errors;

namespace PinentryForWindows.Windows.Broker;

internal sealed class BrokerIdentity(string directory) {
  private string PrivatePath => Path.Combine(directory, "broker.key.dpapi");
  private string PublicPath => Path.Combine(directory, "broker.cer");
  private string ClientsPath => Path.Combine(directory, "clients");

  public string PublicCertificatePath => PublicPath;

  /// <summary>The paired clients of this broker and the protocols granted to each one.</summary>
  public ClientRegistry Clients => new(ClientsPath);

  public X509Certificate2 GetOrCreateServerCertificate() {
    Directory.CreateDirectory(directory);
    if (File.Exists(PrivatePath) != File.Exists(PublicPath)) {
      throw new CodedException(ErrorCode.BrokerIdentityDamaged,
        $"only one of broker.cer and broker.key.dpapi exists in {directory}");
    }

    if (!File.Exists(PrivatePath)) {
      WriteNewIdentity();
    }

    var encrypted = File.ReadAllBytes(PrivatePath);
    byte[] clear;
    try { clear = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser); }
    catch (CryptographicException error) {
      throw new CodedException(ErrorCode.BrokerIdentityDamaged, null, error);
    }

    try {
      // Schannel cannot use an ephemeral imported private key for TLS on Windows.
      // Without PersistKeySet, the temporary user key is removed with the certificate handle.
      var certificate = X509CertificateLoader.LoadPkcs12(clear, string.Empty,
        X509KeyStorageFlags.UserKeySet);

      if (certificate.HasPrivateKey) {
        return certificate;
      }

      certificate.Dispose();
      throw new CodedException(ErrorCode.BrokerIdentityDamaged);
    }
    catch (CryptographicException error) {
      throw new CodedException(ErrorCode.BrokerIdentityDamaged, null, error);
    }
    finally { CryptographicOperations.ZeroMemory(clear); }
  }

  /// <summary>
  ///   Replaces the broker key and certificate while keeping every paired client. Each relay must pin the
  ///   new public certificate before it can connect again.
  /// </summary>
  public void RenewServerCertificate() {
    if (!File.Exists(PrivatePath) ||
        !File.Exists(PublicPath)) {
      throw new CodedException(ErrorCode.BrokerIdentityMissing, $"no broker identity was found in {directory}");
    }

    WriteNewIdentity();
  }

  /// <summary>Expiry of the broker certificate, or <see langword="null" /> when no identity exists.</summary>
  public DateTime? ServerCertificateExpiry() {
    if (!File.Exists(PublicPath)) {
      return null;
    }

    using var certificate = CertificateFile.Load(PublicPath, ErrorCode.BrokerIdentityDamaged);
    return certificate.NotAfter.ToUniversalTime();
  }

  /// <summary>
  ///   Pairs a renewed client certificate and drops every other pairing of the same origin, with its grants, so
  ///   a renewal never leaves the previous certificate accepted.
  /// </summary>
  public void ReplaceClient(string certificatePath, string origin) {
    using var certificate = CertificateFile.Load(certificatePath);
    var fingerprint = Fingerprint(certificate);
    if (!File.Exists(Path.Combine(ClientsPath, fingerprint + ".origin"))) {
      ApproveClient(certificatePath, origin);
    }

    var clients = Clients;
    foreach (var stale in clients.List().Where(client =>
               string.Equals(client.Origin, origin, StringComparison.Ordinal) &&
               !string.Equals(client.Fingerprint, fingerprint, StringComparison.Ordinal)))
      clients.Remove(stale);
  }

  private void WriteNewIdentity() {
    using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    var request = new CertificateRequest("CN=pfw-broker", key, HashAlgorithmName.SHA256);
    request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
    request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));

    using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1),
      DateTimeOffset.UtcNow.AddYears(1));
    var pkcs12 = certificate.Export(X509ContentType.Pkcs12, string.Empty);

    try {
      var protectedBytes = ProtectedData.Protect(pkcs12, null, DataProtectionScope.CurrentUser);
      File.WriteAllBytes(PrivatePath, protectedBytes);
      File.WriteAllBytes(PublicPath, certificate.Export(X509ContentType.Cert));
    }
    finally { CryptographicOperations.ZeroMemory(pkcs12); }
  }

  public void ApproveClient(string certificatePath, string origin) {
    if (origin.Length is < 5 or > 80 ||
        !origin.StartsWith("wsl:", StringComparison.Ordinal) ||
        origin.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not (':' or '-' or '_' or '.'))) {
      throw new CodedException(ErrorCode.InvalidOrigin);
    }

    using var certificate = CertificateFile.Load(certificatePath);
    CheckValidity(certificate);
    Directory.CreateDirectory(ClientsPath);
    var fingerprint = Fingerprint(certificate);
    var publicPath = Path.Combine(ClientsPath, fingerprint + ".cer");
    var originPath = Path.Combine(ClientsPath, fingerprint + ".origin");

    if (File.Exists(publicPath) ||
        File.Exists(originPath)) {
      throw new CodedException(ErrorCode.ClientAlreadyPaired);
    }

    File.WriteAllBytes(publicPath, certificate.Export(X509ContentType.Cert));
    File.WriteAllText(originPath, origin, Encoding.UTF8);
  }

  public string? OriginFor(X509Certificate2 certificate) {
    var fingerprint = Fingerprint(certificate);
    var publicPath = Path.Combine(ClientsPath, fingerprint + ".cer");
    var originPath = Path.Combine(ClientsPath, fingerprint + ".origin");

    if (!File.Exists(publicPath) ||
        !File.Exists(originPath)) {
      return null;
    }

    try {
      CheckValidity(certificate);
      var pinned = File.ReadAllBytes(publicPath);
      if (!CryptographicOperations.FixedTimeEquals(pinned, certificate.RawData)) {
        return null;
      }

      var origin = File.ReadAllText(originPath, Encoding.UTF8);
      return origin.Length is >= 5 and <= 80 && origin.StartsWith("wsl:", StringComparison.Ordinal)
        ? origin + "#" + fingerprint
        : null;
    }
    catch (Exception error) when (error is IOException or CryptographicException or CodedException) {
      // An expired or unreadable pairing is a refusal, never an error the peer could observe.
      return null;
    }
  }

  public IReadOnlyList<string> PairedDistributions() {
    if (!Directory.Exists(ClientsPath)) {
      return [];
    }

    var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    foreach (var file in Directory.EnumerateFiles(ClientsPath, "*.origin")) {
      if (!File.Exists(Path.ChangeExtension(file, ".cer"))) {
        continue;
      }

      try {
        var origin = File.ReadAllText(file, Encoding.UTF8);
        if (origin.StartsWith("wsl:", StringComparison.Ordinal) &&
            origin.Length is >= 5 and <= 80) {
          names.Add(origin[4..]);
        }
      }
      catch (IOException) {
        /* Ignore a concurrently revoked pairing. */
      }
    }

    return names.Order(StringComparer.OrdinalIgnoreCase).ToArray();
  }

  public void Remove() {
    if (Directory.Exists(ClientsPath)) {
      Clients.RemoveAll();

      if (!Directory.EnumerateFileSystemEntries(ClientsPath).Any()) {
        Directory.Delete(ClientsPath);
      }
    }

    if (File.Exists(PublicPath)) {
      File.Delete(PublicPath);
    }

    if (File.Exists(PrivatePath)) {
      File.Delete(PrivatePath);
    }
  }

  internal static string Fingerprint(X509Certificate2 certificate)
    => Convert.ToHexString(SHA256.HashData(certificate.RawData));

  private static void CheckValidity(X509Certificate2 certificate) {
    var now = DateTime.UtcNow;
    if (certificate.NotBefore.ToUniversalTime() > now ||
        certificate.NotAfter.ToUniversalTime() <= now) {
      throw new CodedException(ErrorCode.CertificateNotValid);
    }
  }
}
