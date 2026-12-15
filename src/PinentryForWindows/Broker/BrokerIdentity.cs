// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using PinentryForWindows.Errors;

namespace PinentryForWindows.Broker;

internal sealed class BrokerIdentity(string directory) {
  private string PrivatePath => Path.Combine(directory, "broker.key.dpapi");
  private string PublicPath => Path.Combine(directory, "broker.cer");
  private string ClientsPath => Path.Combine(directory, "clients");

  public string PublicCertificatePath => PublicPath;

  public X509Certificate2 GetOrCreateServerCertificate() {
    Directory.CreateDirectory(directory);
    if (File.Exists(PrivatePath) != File.Exists(PublicPath)) {
      throw new PfwException(PfwErrorCode.BrokerIdentityDamaged,
        $"only one of broker.cer and broker.key.dpapi exists in {directory}");
    }

    if (!File.Exists(PrivatePath)) {
      WriteNewIdentity();
    }

    var encrypted = File.ReadAllBytes(PrivatePath);
    byte[] clear;
    try { clear = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser); }
    catch (CryptographicException error) {
      throw new PfwException(PfwErrorCode.BrokerIdentityDamaged, null, error);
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
      throw new PfwException(PfwErrorCode.BrokerIdentityDamaged);
    }
    catch (CryptographicException error) {
      throw new PfwException(PfwErrorCode.BrokerIdentityDamaged, null, error);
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
      throw new PfwException(PfwErrorCode.BrokerIdentityMissing, $"no broker identity was found in {directory}");
    }

    WriteNewIdentity();
  }

  /// <summary>Expiry of the broker certificate, or <see langword="null" /> when no identity exists.</summary>
  public DateTime? ServerCertificateExpiry() {
    if (!File.Exists(PublicPath)) {
      return null;
    }

    using var certificate = PfwCertificateFile.Load(PublicPath, PfwErrorCode.BrokerIdentityDamaged);
    return certificate.NotAfter.ToUniversalTime();
  }

  /// <summary>Paired origins with the expiry of their pinned client certificate.</summary>
  public IReadOnlyList<(string Origin, DateTime Expiry)> ClientCertificateExpiries()
    => ClientPairings().Select(static pairing => (pairing.Origin, pairing.Expiry)).ToArray();

  /// <summary>Paired origins with expiry and whether <c>gpg-agent-extra</c> forwarding is approved.</summary>
  public IReadOnlyList<(string Origin, DateTime Expiry, bool AgentApproved)> ClientPairings() {
    var result = new List<(string Origin, DateTime Expiry, bool AgentApproved)>();
    if (!Directory.Exists(ClientsPath)) {
      return result;
    }

    foreach (var originPath in Directory.EnumerateFiles(ClientsPath, "*.origin")) {
      try {
        using var certificate = X509CertificateLoader.LoadCertificateFromFile(Path.ChangeExtension(originPath, ".cer"));
        var agentApproved = File.Exists(Path.ChangeExtension(originPath, ".agent-extra"));
        result.Add((File.ReadAllText(originPath, Encoding.UTF8), certificate.NotAfter.ToUniversalTime(),
          agentApproved));
      }
      catch (Exception error) when (error is IOException or CryptographicException) {
        /* Ignore a concurrently revoked or damaged pairing. */
      }
    }

    return result;
  }

  /// <summary>
  ///   Pairs a renewed client certificate and drops every other pairing of the same origin, so a renewal
  ///   never leaves the previous certificate accepted.
  /// </summary>
  public void ReplaceClient(string certificatePath, string origin) {
    using var certificate = PfwCertificateFile.Load(certificatePath);
    var fingerprint = Fingerprint(certificate);
    if (!File.Exists(Path.Combine(ClientsPath, fingerprint + ".origin"))) {
      ApproveClient(certificatePath, origin);
    }

    foreach (var originPath in Directory.EnumerateFiles(ClientsPath, "*.origin")) {
      if (string.Equals(Path.GetFileNameWithoutExtension(originPath), fingerprint, StringComparison.Ordinal) ||
          !string.Equals(File.ReadAllText(originPath, Encoding.UTF8), origin, StringComparison.Ordinal)) {
        continue;
      }

      File.Delete(originPath);
      File.Delete(Path.ChangeExtension(originPath, ".cer"));
      var agentPath = Path.ChangeExtension(originPath, ".agent-extra");
      if (File.Exists(agentPath)) {
        File.Delete(agentPath);
      }
    }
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
      throw new PfwException(PfwErrorCode.InvalidOrigin);
    }

    using var certificate = PfwCertificateFile.Load(certificatePath);
    CheckValidity(certificate);
    Directory.CreateDirectory(ClientsPath);
    var fingerprint = Fingerprint(certificate);
    var publicPath = Path.Combine(ClientsPath, fingerprint + ".cer");
    var originPath = Path.Combine(ClientsPath, fingerprint + ".origin");

    if (File.Exists(publicPath) ||
        File.Exists(originPath)) {
      throw new PfwException(PfwErrorCode.ClientAlreadyPaired);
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
    catch (Exception error) when (error is IOException or CryptographicException or PfwException) {
      // An expired or unreadable pairing is a refusal, never an error the peer could observe.
      return null;
    }
  }

  public void ApproveAgentClient(string certificatePath) {
    using var certificate = PfwCertificateFile.Load(certificatePath);
    CheckValidity(certificate);
    var fingerprint = Fingerprint(certificate);
    var publicPath = Path.Combine(ClientsPath, fingerprint + ".cer");
    var originPath = Path.Combine(ClientsPath, fingerprint + ".origin");

    if (!File.Exists(publicPath) ||
        !File.Exists(originPath) ||
        !CryptographicOperations.FixedTimeEquals(File.ReadAllBytes(publicPath), certificate.RawData)) {
      throw new PfwException(PfwErrorCode.ClientNotPaired);
    }

    var agentPath = Path.Combine(ClientsPath, fingerprint + ".agent-extra");
    File.WriteAllText(agentPath, "gpg-agent-extra\n", Encoding.UTF8);
  }

  public void RevokeAgentClient(X509Certificate2 certificate) {
    var fingerprint = Fingerprint(certificate);
    var agentPath = Path.Combine(ClientsPath, fingerprint + ".agent-extra");
    if (File.Exists(agentPath)) {
      File.Delete(agentPath);
    }
  }

  public bool IsAgentClientApproved(X509Certificate2 certificate) {
    if (OriginFor(certificate) is null) {
      return false;
    }

    var fingerprint = Fingerprint(certificate);
    return File.Exists(Path.Combine(ClientsPath, fingerprint + ".agent-extra"));
  }

  public void RevokeClient(X509Certificate2 certificate) {
    var fingerprint = Fingerprint(certificate);
    var publicPath = Path.Combine(ClientsPath, fingerprint + ".cer");
    var originPath = Path.Combine(ClientsPath, fingerprint + ".origin");
    var agentPath = Path.Combine(ClientsPath, fingerprint + ".agent-extra");

    if (File.Exists(agentPath)) {
      File.Delete(agentPath);
    }

    if (File.Exists(originPath)) {
      File.Delete(originPath);
    }

    if (File.Exists(publicPath)) {
      File.Delete(publicPath);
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
      foreach (var originPath in Directory.EnumerateFiles(ClientsPath, "*.origin")) {
        var fingerprint = Path.GetFileNameWithoutExtension(originPath);

        if (fingerprint.Length != 64 ||
            !fingerprint.All(Uri.IsHexDigit)) {
          continue;
        }

        File.Delete(originPath);
        var certificatePath = Path.Combine(ClientsPath, fingerprint + ".cer");
        var agentPath = Path.Combine(ClientsPath, fingerprint + ".agent-extra");

        if (File.Exists(certificatePath)) {
          File.Delete(certificatePath);
        }

        if (File.Exists(agentPath)) {
          File.Delete(agentPath);
        }
      }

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

  private static string Fingerprint(X509Certificate2 certificate)
    => Convert.ToHexString(SHA256.HashData(certificate.RawData));

  private static void CheckValidity(X509Certificate2 certificate) {
    var now = DateTime.UtcNow;
    if (certificate.NotBefore.ToUniversalTime() > now ||
        certificate.NotAfter.ToUniversalTime() <= now) {
      throw new PfwException(PfwErrorCode.CertificateNotValid);
    }
  }
}
