// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Contracts.Protocols;
using PinentryForWindows.Windows.Broker;

namespace PinentryForWindows.Windows.Tests.Broker;

public sealed class BrokerTlsAlpnTests {
  [Fact]
  public async Task No_alpn_client_defaults_to_pinentry_channel() {
    var directory = TestDirectory();
    try {
      var identity = new BrokerIdentity(directory);
      using var serverCert = identity.GetOrCreateServerCertificate();
      using var clientCert = CreateClientCertificate(directory, "client.cer", out var clientPublicPath);
      identity.ApproveClient(clientPublicPath, "wsl:archlinux");

      var (serverStream, clientStream) = await CreateLoopbackPairAsync(TestContext.Current.CancellationToken);
      await using var serverScope = serverStream;
      await using var clientScope = clientStream;

      var serverTask = BrokerTls.AuthenticateAsync(serverStream, serverCert, identity, [],
        TestContext.Current.CancellationToken);
      var clientTask = AuthenticateClientAsync(clientStream, clientCert, null, TestContext.Current.CancellationToken);

      await using var authenticated = await serverTask;
      await using var clientTls = await clientTask;

      Assert.StartsWith("wsl:archlinux#", authenticated.Origin);
      Assert.Equal(KnownProtocols.PINENTRY, authenticated.Protocol);
    }
    finally { Directory.Delete(directory, true); }
  }

  [Fact]
  public async Task Client_offering_pinentry_negotiates_it() {
    var directory = TestDirectory();
    try {
      var identity = new BrokerIdentity(directory);
      using var serverCert = identity.GetOrCreateServerCertificate();
      using var clientCert = CreateClientCertificate(directory, "client.cer", out var clientPublicPath);
      identity.ApproveClient(clientPublicPath, "wsl:archlinux");

      var (serverStream, clientStream) = await CreateLoopbackPairAsync(TestContext.Current.CancellationToken);
      await using var serverScope = serverStream;
      await using var clientScope = clientStream;

      var serverTask = BrokerTls.AuthenticateAsync(serverStream, serverCert, identity, [],
        TestContext.Current.CancellationToken);
      var clientTask = AuthenticateClientAsync(clientStream, clientCert, BrokerProtocols.Pinentry,
        TestContext.Current.CancellationToken);

      await using var authenticated = await serverTask;
      await using var clientTls = await clientTask;

      Assert.Equal(BrokerProtocols.Pinentry, clientTls.NegotiatedApplicationProtocol);
      Assert.StartsWith("wsl:archlinux#", authenticated.Origin);
      Assert.Equal(KnownProtocols.PINENTRY, authenticated.Protocol);
    }
    finally { Directory.Delete(directory, true); }
  }

  [Fact]
  public async Task Module_protocol_is_negotiated_when_a_module_serves_it() {
    var directory = TestDirectory();
    try {
      var identity = new BrokerIdentity(directory);
      using var serverCert = identity.GetOrCreateServerCertificate();
      using var clientCert = CreateClientCertificate(directory, "client.cer", out var clientPublicPath);
      identity.ApproveClient(clientPublicPath, "wsl:archlinux");
      var protocol = new SslApplicationProtocol("pfw-fake/1");

      var (serverStream, clientStream) = await CreateLoopbackPairAsync(TestContext.Current.CancellationToken);
      await using var serverScope = serverStream;
      await using var clientScope = clientStream;

      var serverTask = BrokerTls.AuthenticateAsync(serverStream, serverCert, identity, [protocol],
        TestContext.Current.CancellationToken);
      var clientTask = AuthenticateClientAsync(clientStream, clientCert, protocol,
        TestContext.Current.CancellationToken);

      await using var authenticated = await serverTask;
      await using var clientTls = await clientTask;

      Assert.Equal("pfw-fake/1", authenticated.Protocol);
      Assert.Equal("wsl:archlinux", authenticated.OriginLabel);
      Assert.Equal(BrokerIdentity.Fingerprint(clientCert), authenticated.Fingerprint);
    }
    finally { Directory.Delete(directory, true); }
  }

  [Theory]
  [InlineData(KnownProtocols.SSH_AGENT)]
  [InlineData(KnownProtocols.GPG_AGENT_EXTRA)]
  public async Task Forwarding_protocols_are_refused_even_when_granted(string protocol) {
    var directory = TestDirectory();
    try {
      var identity = new BrokerIdentity(directory);
      using var serverCert = identity.GetOrCreateServerCertificate();
      using var clientCert = CreateClientCertificate(directory, "client.cer", out var clientPublicPath);
      identity.ApproveClient(clientPublicPath, "wsl:archlinux");
      Grant(identity, clientPublicPath, protocol);

      var (serverStream, clientStream) = await CreateLoopbackPairAsync(TestContext.Current.CancellationToken);
      await using var serverScope = serverStream;
      await using var clientScope = clientStream;

      var serverTask = BrokerTls.AuthenticateAsync(serverStream, serverCert, identity, [],
        TestContext.Current.CancellationToken);
      var clientTask = AuthenticateClientAsync(clientStream, clientCert, new SslApplicationProtocol(protocol),
        TestContext.Current.CancellationToken);

      var serverError = await Record.ExceptionAsync(() => serverTask);
      var clientError = await Record.ExceptionAsync(() => clientTask);
      Assert.Equal(ErrorCode.TlsHandshakeFailed, Assert.IsType<CodedException>(serverError).Code);
      Assert.True(clientError is AuthenticationException or IOException,
        $"Expected handshake failure on client, got: {clientError}");
    }
    finally { Directory.Delete(directory, true); }
  }

  private static async Task<(NetworkStream Server, NetworkStream Client)>
    CreateLoopbackPairAsync(CancellationToken ct) {
    using var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    var port = ((IPEndPoint)listener.LocalEndpoint).Port;

    var clientSocket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
    var acceptTask = listener.AcceptSocketAsync(ct);
    await clientSocket.ConnectAsync(IPAddress.Loopback, port, ct).ConfigureAwait(false);
    var serverSocket = await acceptTask.ConfigureAwait(false);

    return (new NetworkStream(serverSocket, true), new NetworkStream(clientSocket, true));
  }

  private static async Task<SslStream> AuthenticateClientAsync(Stream transport, X509Certificate2 clientCert,
    SslApplicationProtocol? alpn, CancellationToken ct) {
    var ssl = new SslStream(transport, false, static (_, _, _, _) => true);
    var options = new SslClientAuthenticationOptions {
      TargetHost = "pfw-broker",
      ClientCertificates = [clientCert],
      EnabledSslProtocols = SslProtocols.Tls13,
      AllowRenegotiation = false,
      CertificateRevocationCheckMode = X509RevocationMode.NoCheck
    };
    if (alpn is not null) {
      options.ApplicationProtocols = [alpn.Value];
    }

    try {
      await ssl.AuthenticateAsClientAsync(options, ct).ConfigureAwait(false);
      return ssl;
    }
    catch {
      await ssl.DisposeAsync().ConfigureAwait(false);
      throw;
    }
  }

  internal static X509Certificate2 CreateClientCertificate(string directory, string fileName, out string publicPath) {
    using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    var request = new CertificateRequest("CN=pfw-test-client", key, HashAlgorithmName.SHA256);
    request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
    request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.2")], false));
    using var created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
    publicPath = Path.Combine(directory, fileName);
    File.WriteAllBytes(publicPath, created.Export(X509ContentType.Cert));
    var pkcs12 = created.Export(X509ContentType.Pkcs12, string.Empty);
    try {
      return X509CertificateLoader.LoadPkcs12(pkcs12, string.Empty, X509KeyStorageFlags.UserKeySet);
    }
    finally { CryptographicOperations.ZeroMemory(pkcs12); }
  }

  private static void Grant(BrokerIdentity identity, string certificatePath, string alpn) {
    var clients = identity.Clients;
    clients.Grant(clients.Resolve(certificatePath), alpn);
  }

  private static string TestDirectory() {
    var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
    var directory = Path.Combine(root, "artifacts", "tests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    return directory;
  }
}
