// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Contracts.Protocols;
using PinentryForWindows.Linux.Security;
using PinentryForWindows.Tests.Shared;

namespace PinentryForWindows.Linux.Tests;

public sealed class RelayTlsTests {
  [Fact]
  public async Task Broker_with_another_certificate_is_reported_as_a_mismatch() {
    if (OperatingSystem.IsLinux()) {
      await RunAsync(false, [RelayTls.PinentryProtocol], async connect =>
      {
        await ErrorAssert.ThrowsAsync(ErrorCode.BrokerMismatch, connect).ConfigureAwait(false);
      });
    }
  }

  [Fact]
  public async Task Pinned_broker_negotiates_pinentry() {
    if (OperatingSystem.IsLinux()) {
      await RunAsync(true, [RelayTls.PinentryProtocol], async connect =>
      {
        var stream = await connect().ConfigureAwait(false);
        await using var scope = stream.ConfigureAwait(false);
        Assert.Equal(new SslApplicationProtocol(KnownProtocols.PINENTRY), stream.NegotiatedApplicationProtocol);
      });
    }
  }

  [Fact]
  public async Task Pinned_broker_from_before_alpn_still_serves_pinentry() {
    if (OperatingSystem.IsLinux()) {
      await RunAsync(true, null, async connect =>
      {
        var stream = await connect().ConfigureAwait(false);
        await using var scope = stream.ConfigureAwait(false);
        Assert.True(stream.NegotiatedApplicationProtocol.Protocol.IsEmpty);
      });
    }
  }

  [Fact]
  public async Task Broker_serving_only_another_protocol_fails_the_handshake() {
    if (OperatingSystem.IsLinux()) {
      await RunAsync(true, [new SslApplicationProtocol(KnownProtocols.SSH_AGENT)], async connect =>
      {
        await ErrorAssert.ThrowsAsync(ErrorCode.TlsHandshakeFailed, connect).ConfigureAwait(false);
      });
    }
  }

  [Fact]
  public async Task Module_protocol_is_negotiated_when_the_broker_offers_it() {
    if (OperatingSystem.IsLinux()) {
      await RunAsync(true, [new SslApplicationProtocol("pfw-fake/1")], async connect =>
      {
        var stream = await connect().ConfigureAwait(false);
        await using var scope = stream.ConfigureAwait(false);
        Assert.Equal("pfw-fake/1", stream.NegotiatedApplicationProtocol.ToString());
      }, new SslApplicationProtocol("pfw-fake/1"));
    }
  }

  [Fact]
  public async Task Module_protocol_the_broker_does_not_offer_fails_the_handshake() {
    if (OperatingSystem.IsLinux()) {
      await RunAsync(true, [RelayTls.PinentryProtocol], async connect =>
      {
        await ErrorAssert.ThrowsAsync(ErrorCode.TlsHandshakeFailed, connect).ConfigureAwait(false);
      }, new SslApplicationProtocol("pfw-fake/1"));
    }
  }

  [Fact]
  public async Task Module_protocol_with_a_broker_from_before_alpn_fails_the_handshake() {
    if (OperatingSystem.IsLinux()) {
      await RunAsync(true, null, async connect =>
      {
        await ErrorAssert.ThrowsAsync(ErrorCode.TlsHandshakeFailed, connect).ConfigureAwait(false);
      }, new SslApplicationProtocol("pfw-fake/1"));
    }
  }

  [SupportedOSPlatform("linux")]
  [SuppressMessage("ReSharper", "AccessToDisposedClosure",
    Justification = "verify awaits the connect callback before tcp and the client certificate leave scope.")]
  private static async Task RunAsync(bool pinPresented, List<SslApplicationProtocol>? offered,
    Func<Func<Task<SslStream>>, Task> verify, SslApplicationProtocol? requested = null) {
    var ct = TestContext.Current.CancellationToken;
    var directory = Directory.CreateTempSubdirectory("pfw-tls-").FullName;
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
      await verify(() => RelayTls.AuthenticateAsync(tcp.GetStream(), identity, client,
        requested ?? RelayTls.PinentryProtocol, ct)).ConfigureAwait(false);
      _ = await Record.ExceptionAsync(() => server).ConfigureAwait(false);
    }
    finally { Directory.Delete(directory, true); }
  }

  private static async Task RunBrokerAsync(TcpListener listener, X509Certificate2 certificate,
    List<SslApplicationProtocol>? offered, CancellationToken ct) {
    using var accepted = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
    var stream = new SslStream(accepted.GetStream(), false, static (_, _, _, _) => true);
    await using var scope = stream.ConfigureAwait(false);
    await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions {
      ServerCertificate = certificate,
      ClientCertificateRequired = true,
      EnabledSslProtocols = SslProtocols.Tls13,
      CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
      ApplicationProtocols = offered
    }, ct).ConfigureAwait(false);
  }

  private static X509Certificate2 CreateBroker() {
    using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    var request = new CertificateRequest("CN=pfw-broker", key, HashAlgorithmName.SHA256);
    return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
  }
}
