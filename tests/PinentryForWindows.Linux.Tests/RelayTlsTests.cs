// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using PinentryForWindows.Errors;
using PinentryForWindows.Linux.Security;
using PinentryForWindows.Tests.Shared;

namespace PinentryForWindows.Linux.Tests;

public sealed class RelayTlsTests {
  [Fact]
  public async Task Broker_with_another_certificate_is_reported_as_a_mismatch() {
    if (OperatingSystem.IsLinux()) {
      await VerifyAsync(false, RelayTls.GpgAgentExtraProtocol, PfwErrorCode.BrokerMismatch);
    }
  }

  [Fact]
  public async Task Pinned_broker_without_the_agent_protocol_is_reported_as_forwarding_disabled() {
    if (OperatingSystem.IsLinux()) {
      await VerifyAsync(true, new SslApplicationProtocol("pfw-pinentry/1"), PfwErrorCode.AgentForwardingDisabled);
    }
  }

  [Fact]
  public async Task Pinned_broker_without_the_ssh_protocol_is_reported_as_ssh_forwarding_disabled() {
    if (OperatingSystem.IsLinux()) {
      await VerifyAsync(true, RelayTls.GpgAgentExtraProtocol, PfwErrorCode.SshForwardingDisabled,
        RelayTls.SshAgentProtocol);
    }
  }

  [SupportedOSPlatform("linux")]
  private static async Task VerifyAsync(bool pinPresented, SslApplicationProtocol offered, PfwErrorCode expected,
    SslApplicationProtocol? requested = null) {
    var ct = TestContext.Current.CancellationToken;
    var directory = Directory.CreateTempSubdirectory("pfw-relay-tls-").FullName;
    try {
      var identity = new RelayIdentity(Path.Combine(directory, "identity"));
      identity.Create();
      using var presented = CreateBroker();
      using var another = CreateBroker();
      var pinPath = Path.Combine(directory, "broker.cer");
      await File.WriteAllBytesAsync(pinPath, (pinPresented ? presented : another).Export(X509ContentType.Cert), ct)
        .ConfigureAwait(false);
      identity.TrustBroker(pinPath);

      using var listener = new TcpListener(IPAddress.Loopback, 0);
      listener.Start();
      var server = RunBrokerAsync(listener, presented, offered, ct);
      using var tcp = new TcpClient();
      await tcp.ConnectAsync((IPEndPoint)listener.LocalEndpoint, ct).ConfigureAwait(false);
      using var client = identity.LoadClientCertificate();
      await PfwAssert.ThrowsAsync(expected, () => RelayTls.AuthenticateAsync(tcp.GetStream(), identity, client, ct,
        requested ?? RelayTls.GpgAgentExtraProtocol)).ConfigureAwait(false);
      _ = await Record.ExceptionAsync(() => server).ConfigureAwait(false);
    }
    finally { Directory.Delete(directory, true); }
  }

  private static async Task RunBrokerAsync(TcpListener listener, X509Certificate2 certificate,
    SslApplicationProtocol offered, CancellationToken ct) {
    using var accepted = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
    var stream = new SslStream(accepted.GetStream(), false, static (_, _, _, _) => true);
    await using var scope = stream.ConfigureAwait(false);
    await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions {
      ServerCertificate = certificate,
      ClientCertificateRequired = true,
      EnabledSslProtocols = SslProtocols.Tls13,
      CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
      ApplicationProtocols = [offered]
    }, ct).ConfigureAwait(false);
  }

  private static X509Certificate2 CreateBroker() {
    using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    var request = new CertificateRequest("CN=pfw-broker", key, HashAlgorithmName.SHA256);
    return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
  }
}
