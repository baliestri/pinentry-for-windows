// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Contracts.Protocols;
using PinentryForWindows.Tests.Shared;
using PinentryForWindows.Windows.Broker;

namespace PinentryForWindows.Windows.Tests.Broker;

public sealed class BrokerIdentityTests {
  [Fact]
  public void Only_explicitly_paired_client_is_accepted_and_revocation_is_immediate() {
    var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
    var directory = Path.Combine(root, "artifacts", "tests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    try {
      var identity = new BrokerIdentity(directory);
      using var server = identity.GetOrCreateServerCertificate();
      Assert.True(server.HasPrivateKey);

      using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
      var request = new CertificateRequest("CN=pfw-test-client", key, HashAlgorithmName.SHA256);
      using var client = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
      var publicPath = Path.Combine(directory, "client.cer");
      File.WriteAllBytes(publicPath, client.Export(X509ContentType.Cert));

      Assert.Null(identity.OriginFor(client));
      ErrorAssert.Throws(ErrorCode.InvalidOrigin, () => identity.ApproveClient(publicPath, "windows"));
      identity.ApproveClient(publicPath, "wsl:archlinux");
      ErrorAssert.Throws(ErrorCode.ClientAlreadyPaired, () => identity.ApproveClient(publicPath, "wsl:archlinux"));
      Assert.StartsWith("wsl:archlinux#", identity.OriginFor(client));
      Assert.Contains("archlinux", identity.PairedDistributions(), StringComparer.Ordinal);
      identity.Clients.Remove(identity.Clients.Resolve(publicPath));
      Assert.Null(identity.OriginFor(client));
      Assert.Empty(identity.PairedDistributions());
      identity.ApproveClient(publicPath, "wsl:archlinux");
      identity.Remove();
      Assert.Null(identity.OriginFor(client));
      Assert.True(File.Exists(publicPath)); // An unrelated public file is not broker-owned.
    }
    finally { Directory.Delete(directory, true); }
  }

  [Fact]
  public void Renewing_the_broker_certificate_keeps_paired_clients() {
    var directory = TestDirectory();
    try {
      var identity = new BrokerIdentity(directory);
      Assert.Null(identity.ServerCertificateExpiry());
      ErrorAssert.Throws(ErrorCode.BrokerIdentityMissing, identity.RenewServerCertificate);

      byte[] before;
      using (var server = identity.GetOrCreateServerCertificate()) { before = server.RawData; }

      using var client = CreateClient(directory, "client.cer", out var publicPath);
      identity.ApproveClient(publicPath, "wsl:archlinux");
      identity.RenewServerCertificate();

      using var renewed = identity.GetOrCreateServerCertificate();
      Assert.True(renewed.HasPrivateKey);
      Assert.NotEqual(before, renewed.RawData);
      Assert.Equal(renewed.RawData, File.ReadAllBytes(identity.PublicCertificatePath));
      Assert.StartsWith("wsl:archlinux#", identity.OriginFor(client));
      Assert.True(identity.ServerCertificateExpiry() > DateTime.UtcNow.AddDays(300));
    }
    finally { Directory.Delete(directory, true); }
  }

  [Fact]
  public void Replacing_a_client_drops_only_the_previous_pairing_of_that_origin() {
    var directory = TestDirectory();
    try {
      var identity = new BrokerIdentity(directory);
      using var previous = CreateClient(directory, "previous.cer", out var previousPath);
      using var other = CreateClient(directory, "other.cer", out var otherPath);
      using var renewed = CreateClient(directory, "renewed.cer", out var renewedPath);
      identity.ApproveClient(previousPath, "wsl:archlinux");
      identity.ApproveClient(otherPath, "wsl:ubuntu");

      identity.ReplaceClient(renewedPath, "wsl:archlinux");
      identity.ReplaceClient(renewedPath, "wsl:archlinux"); // Repeating the pairing is harmless.

      Assert.Null(identity.OriginFor(previous));
      Assert.StartsWith("wsl:archlinux#", identity.OriginFor(renewed));
      Assert.StartsWith("wsl:ubuntu#", identity.OriginFor(other));
      var clients = identity.Clients.List();
      Assert.Equal(2, clients.Count);
      Assert.All(clients, entry => Assert.True(entry.Expiry > DateTime.UtcNow));
    }
    finally { Directory.Delete(directory, true); }
  }

  [Fact]
  public void Replace_removes_the_old_pairing_and_its_grants() {
    var directory = TestDirectory();
    try {
      var identity = new BrokerIdentity(directory);
      using var previous = CreateClient(directory, "old.cer", out var oldPath);
      using var renewed = CreateClient(directory, "new.cer", out var newPath);
      identity.ApproveClient(oldPath, "wsl:archlinux");
      var old = identity.Clients.Resolve("wsl:archlinux");
      identity.Clients.Grant(old, KnownProtocols.SSH_AGENT);

      identity.ReplaceClient(newPath, "wsl:archlinux");

      var current = Assert.Single(identity.Clients.List());
      Assert.Equal("wsl:archlinux", current.Origin, StringComparer.Ordinal);
      Assert.NotEqual(old.Fingerprint, current.Fingerprint, StringComparer.Ordinal);
      Assert.Empty(current.Grants);
      Assert.Empty(Directory.EnumerateFiles(Path.Combine(directory, "clients"), old.Fingerprint + ".*"));
    }
    finally { Directory.Delete(directory, true); }
  }

  [Fact]
  public void Removing_the_identity_removes_pairings_grants_and_the_clients_directory() {
    var directory = TestDirectory();
    try {
      var identity = new BrokerIdentity(directory);
      using (identity.GetOrCreateServerCertificate()) { }

      using var client = CreateClient(directory, "client.cer", out var publicPath);
      identity.ApproveClient(publicPath, "wsl:archlinux");
      identity.Clients.Grant(identity.Clients.Resolve(publicPath), KnownProtocols.SSH_AGENT);

      identity.Remove();

      Assert.False(Directory.Exists(Path.Combine(directory, "clients")));
      Assert.False(File.Exists(identity.PublicCertificatePath));
    }
    finally { Directory.Delete(directory, true); }
  }

  [Fact]
  public void Certificate_lifetime_separates_expired_expiring_and_valid() {
    var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    Assert.True(CertificateLifetime.IsExpired(now, now));
    Assert.False(CertificateLifetime.IsExpiringSoon(now, now));
    Assert.True(CertificateLifetime.IsExpiringSoon(now.AddDays(30), now));
    Assert.Equal(29, CertificateLifetime.DaysLeft(now.AddDays(29).AddHours(5), now));
    Assert.False(CertificateLifetime.IsExpiringSoon(now.AddDays(31), now));
    Assert.False(CertificateLifetime.IsExpired(now.AddDays(31), now));
  }

  [Fact]
  public void Expired_client_is_refused_without_an_error() {
    var directory = TestDirectory();
    try {
      var identity = new BrokerIdentity(directory);
      using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
      var request = new CertificateRequest("CN=pfw-test-client", key, HashAlgorithmName.SHA256);
      using var expired =
        request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddDays(-1));
      var publicPath = Path.Combine(directory, "expired.cer");
      File.WriteAllBytes(publicPath, expired.Export(X509ContentType.Cert));
      ErrorAssert.Throws(ErrorCode.CertificateNotValid, () => identity.ApproveClient(publicPath, "wsl:archlinux"));

      // A pairing that expired after it was approved.
      var fingerprint = expired.GetCertHashString(HashAlgorithmName.SHA256);
      var clients = Path.Combine(directory, "clients");
      Directory.CreateDirectory(clients);
      File.WriteAllBytes(Path.Combine(clients, fingerprint + ".cer"), expired.RawData);
      File.WriteAllText(Path.Combine(clients, fingerprint + ".origin"), "wsl:archlinux");
      Assert.Single(identity.Clients.List());
      Assert.Null(identity.OriginFor(expired));
    }
    finally { Directory.Delete(directory, true); }
  }

  private static string TestDirectory() {
    var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
    var directory = Path.Combine(root, "artifacts", "tests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    return directory;
  }

  private static X509Certificate2 CreateClient(string directory, string fileName, out string publicPath) {
    using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    var request = new CertificateRequest("CN=pfw-test-client", key, HashAlgorithmName.SHA256);
    var client = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
    publicPath = Path.Combine(directory, fileName);
    File.WriteAllBytes(publicPath, client.Export(X509ContentType.Cert));
    return client;
  }
}
