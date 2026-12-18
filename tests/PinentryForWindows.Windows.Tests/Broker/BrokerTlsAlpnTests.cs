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
using PinentryForWindows.Tests.Shared;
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

      var serverTask = BrokerTls.AuthenticateAsync(serverStream, serverCert, identity,
        TestContext.Current.CancellationToken, new BrokerOptions(true));
      var clientTask = AuthenticateClientAsync(clientStream, clientCert, null, TestContext.Current.CancellationToken);

      await using var authenticated = await serverTask;
      await using var clientTls = await clientTask;

      Assert.Equal(BrokerChannel.Pinentry, authenticated.Channel);
      Assert.StartsWith("wsl:archlinux#", authenticated.Origin);
    }
    finally { Directory.Delete(directory, true); }
  }

  [Fact]
  public async Task Approved_client_negotiates_gpg_agent_extra_when_broker_enabled() {
    var directory = TestDirectory();
    try {
      var identity = new BrokerIdentity(directory);
      using var serverCert = identity.GetOrCreateServerCertificate();
      using var clientCert = CreateClientCertificate(directory, "client.cer", out var clientPublicPath);
      identity.ApproveClient(clientPublicPath, "wsl:archlinux");
      Grant(identity, clientPublicPath, KnownProtocols.GPG_AGENT_EXTRA);

      var (serverStream, clientStream) = await CreateLoopbackPairAsync(TestContext.Current.CancellationToken);
      await using var serverScope = serverStream;
      await using var clientScope = clientStream;

      var serverTask = BrokerTls.AuthenticateAsync(serverStream, serverCert, identity,
        TestContext.Current.CancellationToken, new BrokerOptions(true));
      var clientTask = AuthenticateClientAsync(clientStream, clientCert, BrokerProtocols.GpgAgentExtra,
        TestContext.Current.CancellationToken);

      await using var authenticated = await serverTask;
      await using var clientTls = await clientTask;

      Assert.Equal(BrokerChannel.GpgAgentExtra, authenticated.Channel);
      Assert.Equal(BrokerProtocols.GpgAgentExtra, clientTls.NegotiatedApplicationProtocol);
    }
    finally { Directory.Delete(directory, true); }
  }

  [Fact]
  public async Task Unapproved_client_is_rejected_for_gpg_agent_extra() {
    var directory = TestDirectory();
    try {
      var identity = new BrokerIdentity(directory);
      using var serverCert = identity.GetOrCreateServerCertificate();
      using var clientCert = CreateClientCertificate(directory, "client.cer", out var clientPublicPath);
      identity.ApproveClient(clientPublicPath, "wsl:archlinux");

      var (serverStream, clientStream) = await CreateLoopbackPairAsync(TestContext.Current.CancellationToken);
      await using var serverScope = serverStream;
      await using var clientScope = clientStream;

      var serverTask = BrokerTls.AuthenticateAsync(serverStream, serverCert, identity,
        TestContext.Current.CancellationToken, new BrokerOptions(true));
      var clientTask = AuthenticateClientAsync(clientStream, clientCert, BrokerProtocols.GpgAgentExtra,
        TestContext.Current.CancellationToken);

      await ErrorAssert.ThrowsAsync(ErrorCode.ClientRejectedNoAgentAccess, () => serverTask);
      try {
        await using var clientTls = await clientTask;
      }
      catch (Exception error) when (error is AuthenticationException or IOException) { }
    }
    finally { Directory.Delete(directory, true); }
  }

  [Fact]
  public async Task Broker_with_agent_disabled_rejects_gpg_agent_extra_even_for_approved_client() {
    var directory = TestDirectory();
    try {
      var identity = new BrokerIdentity(directory);
      using var serverCert = identity.GetOrCreateServerCertificate();
      using var clientCert = CreateClientCertificate(directory, "client.cer", out var clientPublicPath);
      identity.ApproveClient(clientPublicPath, "wsl:archlinux");
      Grant(identity, clientPublicPath, KnownProtocols.GPG_AGENT_EXTRA);

      var (serverStream, clientStream) = await CreateLoopbackPairAsync(TestContext.Current.CancellationToken);
      await using var serverScope = serverStream;
      await using var clientScope = clientStream;

      var serverTask = BrokerTls.AuthenticateAsync(serverStream, serverCert, identity,
        TestContext.Current.CancellationToken);
      var clientTask = AuthenticateClientAsync(clientStream, clientCert, BrokerProtocols.GpgAgentExtra,
        TestContext.Current.CancellationToken);

      var serverError = await Record.ExceptionAsync(() => serverTask);
      var clientError = await Record.ExceptionAsync(() => clientTask);
      Assert.Equal(ErrorCode.TlsHandshakeFailed, Assert.IsType<CodedException>(serverError).Code);
      Assert.True(clientError is AuthenticationException or IOException,
        $"Expected handshake failure on client, got: {clientError}");
    }
    finally { Directory.Delete(directory, true); }
  }

  [Theory]
  [InlineData(true, false, true, null)]
  [InlineData(true, true, false, (int)ErrorCode.ClientRejectedNoSshAccess)]
  [InlineData(false, true, true, (int)ErrorCode.TlsHandshakeFailed)]
  public Task Ssh_channel_needs_its_own_option_and_approval(bool sshEnabled, bool agentApproved, bool sshApproved,
    int? refusal)
    => AssertChannelAsync(BrokerProtocols.SshAgent, BrokerChannel.SshAgent, new BrokerOptions(true, null, sshEnabled),
      agentApproved, sshApproved, (ErrorCode?)refusal);

  [Fact]
  public Task Ssh_approval_does_not_open_the_gpg_agent_channel()
    => AssertChannelAsync(BrokerProtocols.GpgAgentExtra, BrokerChannel.GpgAgentExtra,
      new BrokerOptions(true, null, true), false, true, ErrorCode.ClientRejectedNoAgentAccess);

  private static async Task AssertChannelAsync(SslApplicationProtocol requested, BrokerChannel expected,
    BrokerOptions options, bool agentApproved, bool sshApproved, ErrorCode? refusal) {
    var ct = TestContext.Current.CancellationToken;
    var directory = TestDirectory();
    try {
      var identity = new BrokerIdentity(directory);
      using var serverCert = identity.GetOrCreateServerCertificate();
      using var clientCert = CreateClientCertificate(directory, "client.cer", out var clientPublicPath);
      identity.ApproveClient(clientPublicPath, "wsl:archlinux");
      if (agentApproved) {
        Grant(identity, clientPublicPath, KnownProtocols.GPG_AGENT_EXTRA);
      }

      if (sshApproved) {
        Grant(identity, clientPublicPath, KnownProtocols.SSH_AGENT);
      }

      var (serverStream, clientStream) = await CreateLoopbackPairAsync(ct).ConfigureAwait(false);
      await using var serverScope = serverStream.ConfigureAwait(false);
      await using var clientScope = clientStream.ConfigureAwait(false);
      var serverTask = BrokerTls.AuthenticateAsync(serverStream, serverCert, identity, ct, options);
      var clientTask = AuthenticateClientAsync(clientStream, clientCert, requested, ct);

      if (refusal is { } code) {
        await ErrorAssert.ThrowsAsync(code, () => serverTask).ConfigureAwait(false);
        _ = await Record.ExceptionAsync(() => clientTask).ConfigureAwait(false);
        return;
      }

      var authenticated = await serverTask.ConfigureAwait(false);
      await using var authenticatedScope = authenticated.ConfigureAwait(false);
      var clientTls = await clientTask.ConfigureAwait(false);
      await using var clientTlsScope = clientTls.ConfigureAwait(false);
      Assert.Equal(expected, authenticated.Channel);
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

  private static X509Certificate2 CreateClientCertificate(string directory, string fileName, out string publicPath) {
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
