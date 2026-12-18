// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using PinentryForWindows.Contracts.Errors;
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
      identity.RevokeClient(client);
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
      var expiries = identity.ClientCertificateExpiries();
      Assert.Equal(2, expiries.Count);
      Assert.All(expiries, entry => Assert.True(entry.Expiry > DateTime.UtcNow));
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
  public void Agent_approval_requires_existing_pairing_and_revocation_keeps_pinentry() {
    var directory = TestDirectory();
    try {
      var identity = new BrokerIdentity(directory);
      using var client = CreateClient(directory, "client.cer", out var publicPath);

      ErrorAssert.Throws(ErrorCode.ClientNotPaired, () => identity.ApproveAgentClient(publicPath));
      Assert.False(identity.IsAgentClientApproved(client));

      identity.ApproveClient(publicPath, "wsl:archlinux");
      Assert.False(identity.IsAgentClientApproved(client));

      identity.ApproveAgentClient(publicPath);
      Assert.True(identity.IsAgentClientApproved(client));
      var pairing = Assert.Single(identity.ClientPairings());
      Assert.Equal("wsl:archlinux", pairing.Origin);
      Assert.True(pairing.AgentApproved);

      identity.RevokeAgentClient(client);
      Assert.False(identity.IsAgentClientApproved(client));
      Assert.StartsWith("wsl:archlinux#", identity.OriginFor(client));

      identity.ApproveAgentClient(publicPath);
      identity.RevokeClient(client);
      Assert.False(identity.IsAgentClientApproved(client));
      Assert.Null(identity.OriginFor(client));
    }
    finally { Directory.Delete(directory, true); }
  }

  [Fact]
  public void Ssh_approval_is_separate_from_agent_approval_and_ends_with_the_pairing() {
    var directory = TestDirectory();
    try {
      var identity = new BrokerIdentity(directory);
      using var client = CreateClient(directory, "client.cer", out var publicPath);
      using var renewed = CreateClient(directory, "renewed.cer", out var renewedPath);
      identity.RevokeSshClient(client); // Nothing is paired yet.
      ErrorAssert.Throws(ErrorCode.ClientNotPaired, () => identity.ApproveSshClient(publicPath));

      identity.ApproveClient(publicPath, "wsl:archlinux");
      identity.ApproveAgentClient(publicPath);
      Assert.False(identity.IsSshClientApproved(client));

      identity.ApproveSshClient(publicPath);
      identity.RevokeAgentClient(client);
      var pairing = Assert.Single(identity.ClientPairings());
      Assert.True(pairing.SshApproved);
      Assert.False(pairing.AgentApproved);

      identity.RevokeSshClient(client);
      Assert.False(identity.IsSshClientApproved(client));
      Assert.StartsWith("wsl:archlinux#", identity.OriginFor(client));

      identity.ApproveSshClient(publicPath);
      identity.ReplaceClient(renewedPath, "wsl:archlinux");
      Assert.False(identity.IsSshClientApproved(renewed));
      identity.ApproveClient(publicPath, "wsl:archlinux");
      Assert.False(identity.IsSshClientApproved(client));

      identity.ApproveSshClient(publicPath);
      identity.RevokeClient(client);
      identity.ApproveSshClient(renewedPath);
      identity.Remove();
      Assert.False(Directory.Exists(Path.Combine(directory, "clients")));
    }
    finally { Directory.Delete(directory, true); }
  }

  [Fact]
  public void Replacing_client_drops_previous_agent_approval() {
    var directory = TestDirectory();
    try {
      var identity = new BrokerIdentity(directory);
      using var previous = CreateClient(directory, "previous.cer", out var previousPath);
      using var renewed = CreateClient(directory, "renewed.cer", out var renewedPath);

      identity.ApproveClient(previousPath, "wsl:archlinux");
      identity.ApproveAgentClient(previousPath);
      Assert.True(identity.IsAgentClientApproved(previous));

      identity.ReplaceClient(renewedPath, "wsl:archlinux");
      Assert.False(identity.IsAgentClientApproved(previous));
      Assert.False(identity.IsAgentClientApproved(renewed));
      Assert.StartsWith("wsl:archlinux#", identity.OriginFor(renewed));
    }
    finally { Directory.Delete(directory, true); }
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
      Assert.Single(identity.ClientPairings());
      Assert.Null(identity.OriginFor(expired));
      Assert.False(identity.IsAgentClientApproved(expired));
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
