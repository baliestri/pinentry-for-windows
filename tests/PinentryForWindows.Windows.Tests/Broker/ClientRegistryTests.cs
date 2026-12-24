// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Contracts.Protocols;
using PinentryForWindows.Tests.Shared;
using PinentryForWindows.Windows.Broker;

namespace PinentryForWindows.Windows.Tests.Broker;

public sealed class ClientRegistryTests : IDisposable {
  private readonly string _directory = Path.Combine(Path.GetTempPath(), "pfw-clients-" + Guid.NewGuid().ToString("N"));

  public void Dispose() {
    if (Directory.Exists(_directory)) {
      Directory.Delete(_directory, true);
    }
  }

  [Fact]
  public void Lists_pairings_with_expiry_and_grants() {
    var first = Pair("wsl:archlinux");
    var second = Pair("wsl:debian");
    File.WriteAllText(Path.Combine(_directory, first + ClientRegistry.GRANTS_EXTENSION),
      KnownProtocols.SSH_AGENT + "\n");

    var clients = new ClientRegistry(_directory).List();

    Assert.Equal(["wsl:archlinux", "wsl:debian"], clients.Select(static client => client.Origin),
      StringComparer.Ordinal);
    Assert.Equal([KnownProtocols.SSH_AGENT], clients[0].Grants);
    Assert.Empty(clients[1].Grants);
    Assert.Equal(second, clients[1].Fingerprint);
    Assert.True(clients[0].Expiry > DateTime.UtcNow);
  }

  [Fact]
  public void Resolves_by_origin_fingerprint_prefix_and_certificate_file() {
    var fingerprint = Pair("wsl:archlinux", out var certificatePath);
    var registry = new ClientRegistry(_directory);

    Assert.Equal(fingerprint, registry.Resolve("wsl:archlinux").Fingerprint);
    Assert.Equal(fingerprint, registry.Resolve(fingerprint[..8].ToLowerInvariant()).Fingerprint);
    Assert.Equal(fingerprint, registry.Resolve(certificatePath).Fingerprint);
  }

  [Fact]
  public void Unknown_selectors_are_reported_with_codes() {
    Pair("wsl:archlinux");
    var registry = new ClientRegistry(_directory);

    ErrorAssert.Throws(ErrorCode.ClientNotFound, () => registry.Resolve("wsl:ubuntu"));
    ErrorAssert.Throws(ErrorCode.ClientNotFound, () => registry.Resolve("00000000"));
    ErrorAssert.Throws(ErrorCode.InvalidValue, () => registry.Resolve("abc"));
    ErrorAssert.Throws(ErrorCode.CertificateUnreadable, () => registry.Resolve(Path.Combine(_directory, "x.cer")));
  }

  [Fact]
  public void An_origin_paired_twice_is_ambiguous() {
    Pair("wsl:archlinux");
    Pair("wsl:archlinux");

    ErrorAssert.Throws(ErrorCode.ClientSelectorAmbiguous,
      () => new ClientRegistry(_directory).Resolve("wsl:archlinux"));
  }

  [Fact]
  public void An_unpaired_certificate_file_is_not_paired() {
    Pair("wsl:archlinux");
    var other = WriteCertificate(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".cer"));
    try { ErrorAssert.Throws(ErrorCode.ClientNotPaired, () => new ClientRegistry(_directory).Resolve(other)); }
    finally { File.Delete(other); }
  }

  [Fact]
  public void Remove_deletes_certificate_origin_and_grants_only_of_that_client() {
    var removed = Pair("wsl:archlinux");
    var kept = Pair("wsl:debian");
    var registry = new ClientRegistry(_directory);
    registry.Grant(registry.Resolve("wsl:archlinux"), KnownProtocols.GPG_AGENT_EXTRA);

    registry.Remove(registry.Resolve("wsl:archlinux"));

    Assert.Empty(Directory.EnumerateFiles(_directory, removed + ".*"));
    Assert.Equal(2, Directory.EnumerateFiles(_directory, kept + ".*").Count());
  }

  [Fact]
  public void Grants_are_kept_per_protocol_and_never_imply_each_other() {
    var fingerprint = Pair("wsl:archlinux");
    var registry = new ClientRegistry(_directory);
    var client = registry.Resolve("wsl:archlinux");

    registry.Grant(client, KnownProtocols.SSH_AGENT);
    registry.Grant(client, KnownProtocols.SSH_AGENT);
    registry.Grant(client, "pfw-ssh-agent/2");
    registry.Revoke(client, "pfw-ssh-agent/2");

    Assert.True(registry.HasGrant(fingerprint, KnownProtocols.SSH_AGENT));
    Assert.False(registry.HasGrant(fingerprint, KnownProtocols.GPG_AGENT_EXTRA));
    Assert.False(registry.HasGrant(fingerprint, "pfw-ssh-agent/2"));
    Assert.Equal([KnownProtocols.SSH_AGENT], registry.Resolve("wsl:archlinux").Grants);
  }

  [Theory]
  [InlineData("pfw-pinentry/1")]
  [InlineData("not a protocol")]
  public void Pinentry_and_malformed_protocols_cannot_be_granted(string alpn) {
    Pair("wsl:archlinux");
    var registry = new ClientRegistry(_directory);

    ErrorAssert.Throws(ErrorCode.InvalidValue, () => registry.Grant(registry.Resolve("wsl:archlinux"), alpn));
  }

  [Fact]
  public void Revoking_the_last_grant_removes_the_file() {
    var fingerprint = Pair("wsl:archlinux");
    var registry = new ClientRegistry(_directory);
    var client = registry.Resolve("wsl:archlinux");
    registry.Grant(client, KnownProtocols.SSH_AGENT);

    registry.Revoke(client, KnownProtocols.SSH_AGENT);

    Assert.False(File.Exists(Path.Combine(_directory, fingerprint + ClientRegistry.GRANTS_EXTENSION)));
  }

  [Fact]
  public void Legacy_approvals_become_grants_once() {
    var fingerprint = Pair("wsl:archlinux");
    File.WriteAllText(Path.Combine(_directory, fingerprint + ".agent-extra"), "gpg-agent-extra\n");
    File.WriteAllText(Path.Combine(_directory, fingerprint + ".ssh-agent"), "ssh-agent\n");
    var registry = new ClientRegistry(_directory);

    Assert.Equal(2, registry.MigrateLegacyApprovals());
    Assert.Equal(0, registry.MigrateLegacyApprovals());

    Assert.False(File.Exists(Path.Combine(_directory, fingerprint + ".agent-extra")));
    Assert.False(File.Exists(Path.Combine(_directory, fingerprint + ".ssh-agent")));
    Assert.Equal([KnownProtocols.GPG_AGENT_EXTRA, KnownProtocols.SSH_AGENT],
      registry.Resolve("wsl:archlinux").Grants);
  }

  [Fact]
  public void Legacy_approvals_are_pending_until_they_are_migrated() {
    var fingerprint = Pair("wsl:archlinux");
    var registry = new ClientRegistry(_directory);
    var client = registry.Resolve("wsl:archlinux");
    Assert.Empty(registry.PendingLegacyApprovals(client));

    File.WriteAllText(Path.Combine(_directory, fingerprint + ".agent-extra"), "gpg-agent-extra\n");
    File.WriteAllText(Path.Combine(_directory, fingerprint + ".ssh-agent"), "ssh-agent\n");
    Assert.Equal([KnownProtocols.GPG_AGENT_EXTRA, KnownProtocols.SSH_AGENT],
      registry.PendingLegacyApprovals(client));

    // One that is already a grant is not announced twice, and looking changes nothing.
    registry.Grant(client, KnownProtocols.SSH_AGENT);
    Assert.Equal([KnownProtocols.GPG_AGENT_EXTRA],
      registry.PendingLegacyApprovals(registry.Resolve("wsl:archlinux")));
    Assert.True(File.Exists(Path.Combine(_directory, fingerprint + ".agent-extra")));

    registry.MigrateLegacyApprovals();
    Assert.Empty(registry.PendingLegacyApprovals(registry.Resolve("wsl:archlinux")));
  }

  [Fact]
  public void Remove_all_also_deletes_pairings_whose_certificate_is_damaged() {
    var fingerprint = Pair("wsl:archlinux");
    File.WriteAllText(Path.Combine(_directory, fingerprint + ".cer"), "damaged");
    var registry = new ClientRegistry(_directory);
    Assert.Empty(registry.List());

    registry.RemoveAll();

    Assert.Empty(Directory.EnumerateFiles(_directory, fingerprint + ".*"));
  }

  [Fact]
  public void Missing_directory_lists_nothing()
    => Assert.Empty(new ClientRegistry(Path.Combine(_directory, "absent")).List());

  private string Pair(string origin)
    => Pair(origin, out var _);

  private string Pair(string origin, out string certificatePath) {
    Directory.CreateDirectory(_directory);
    certificatePath = WriteCertificate(Path.Combine(_directory, Guid.NewGuid().ToString("N") + ".source.cer"));
    using var certificate = X509CertificateLoader.LoadCertificateFromFile(certificatePath);
    var fingerprint = Convert.ToHexString(SHA256.HashData(certificate.RawData));
    File.Copy(certificatePath, Path.Combine(_directory, fingerprint + ".cer"));
    File.WriteAllText(Path.Combine(_directory, fingerprint + ".origin"), origin, Encoding.UTF8);
    return fingerprint;
  }

  private static string WriteCertificate(string path) {
    using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    var request = new CertificateRequest("CN=pfw-relay", key, HashAlgorithmName.SHA256);
    using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1),
      DateTimeOffset.UtcNow.AddYears(1));
    File.WriteAllBytes(path, certificate.Export(X509ContentType.Cert));
    return path;
  }
}
