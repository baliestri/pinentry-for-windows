// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Net;
using System.Net.Sockets;
using System.Text;
using PinentryForWindows.Cli.Modules;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Contracts.Modules;
using PinentryForWindows.Tests.Shared;
using PinentryForWindows.Windows.Broker;
using PinentryForWindows.Windows.ModuleChannels;
using PinentryForWindows.Windows.Tests.Broker;

namespace PinentryForWindows.Windows.Tests.ModuleChannels;

public sealed class ModuleChannelTests : IDisposable {
  private const string LABEL = "wsl:archlinux";
  private readonly FakeModuleRoot _root = new();

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  public void Dispose()
    => _root.Dispose();

  [Fact]
  public async Task Module_receives_only_protocol_and_label_and_serves_the_channel() {
    var module = Install();
    var (server, client) = await PairAsync();
    await using var serverScope = server;

    var session = Host().RunAsync(module, FakeModuleRoot.PROTOCOL, LABEL, server, Ct);
    await using (client) {
      await client.WriteAsync("ping\n"u8.ToArray(), Ct);
      var expected = $"fake {FakeModuleRoot.PROTOCOL} {LABEL}\nping\n";
      Assert.Equal(expected, await ReadAsync(client, Encoding.UTF8.GetByteCount(expected)));
    }

    await session;
  }

  [Fact]
  public async Task Module_still_running_after_the_client_left_is_stopped_with_pfw707() {
    var module = Install("session-hang");
    var (server, client) = await PairAsync();
    await using var serverScope = server;

    var session = Host(TimeSpan.FromSeconds(1)).RunAsync(module, FakeModuleRoot.PROTOCOL, LABEL, server, Ct);
    await client.DisposeAsync();

    await ErrorAssert.ThrowsAsync(ErrorCode.ModuleTimedOut, () => session);
  }

  [Fact]
  public async Task Module_failure_is_a_failed_session() {
    var module = Install("session-fail");
    var (server, client) = await PairAsync();
    await using var serverScope = server;

    var session = Host().RunAsync(module, FakeModuleRoot.PROTOCOL, LABEL, server, Ct);
    await client.DisposeAsync();

    await ErrorAssert.ThrowsAsync(ErrorCode.BrokerSessionFailed, () => session);
  }

  [Fact]
  public async Task Process_left_behind_by_a_module_does_not_hold_the_session() {
    var module = Install("session-orphan");
    var (server, client) = await PairAsync();
    await using var serverScope = server;

    var session = Host().RunAsync(module, FakeModuleRoot.PROTOCOL, LABEL, server, Ct);
    await using (client) {
      var expected = $"fake {FakeModuleRoot.PROTOCOL} {LABEL}\n";
      Assert.Equal(expected, await ReadAsync(client, Encoding.UTF8.GetByteCount(expected)));
    }

    // The process left behind keeps the module's stdout open for 12 s.
    await session.WaitAsync(TimeSpan.FromSeconds(8), Ct);
  }

  [Fact]
  public void Offered_protocols_come_from_tunnel_host_modules() {
    _root.Install(FakeModuleRoot.Manifest("fake", ModuleCapabilities.TUNNEL_CLIENT));
    Assert.Empty(Router(out var _).OfferedProtocols());

    _root.Install(FakeModuleRoot.Manifest("fake", ModuleCapabilities.TUNNEL_HOST));
    Assert.Equal(FakeModuleRoot.PROTOCOL, Assert.Single(Router(out var _).OfferedProtocols()).ToString());
  }

  [Fact]
  public async Task Client_without_a_grant_is_refused_with_pfw409() {
    Install();
    var router = Router(out var fingerprint);

    await ErrorAssert.ThrowsAsync(ErrorCode.ClientRejectedNoGrant,
      () => router.RunAsync(Stream.Null, FakeModuleRoot.PROTOCOL, LABEL, fingerprint, Ct));
  }

  [Fact]
  public async Task Protocol_without_a_module_is_refused_with_pfw703() {
    var router = Router(out var fingerprint, true);

    await ErrorAssert.ThrowsAsync(ErrorCode.ModuleNotFound,
      () => router.RunAsync(Stream.Null, FakeModuleRoot.PROTOCOL, LABEL, fingerprint, Ct));
  }

  [Fact]
  public async Task Granted_client_reaches_the_module() {
    Install();
    var router = Router(out var fingerprint, true);
    var (server, client) = await PairAsync();
    await using var serverScope = server;

    var session = router.RunAsync(server, FakeModuleRoot.PROTOCOL, LABEL, fingerprint, Ct);
    await using (client) {
      var expected = $"fake {FakeModuleRoot.PROTOCOL} {LABEL}\n";
      Assert.Equal(expected, await ReadAsync(client, Encoding.UTF8.GetByteCount(expected)));
    }

    await session;
  }

  private InstalledModule Install(string? mode = null) {
    _root.Install(FakeModuleRoot.Manifest(), mode: mode);
    return Catalog().FindByProtocol(FakeModuleRoot.PROTOCOL, ModuleCapabilities.TUNNEL_HOST)!;
  }

  private ModuleCatalog Catalog()
    => new(new ModuleRoots(_root.Root, null));

  private static ModuleSessionHost Host(TimeSpan? timeout = null)
    => new(ChildProcessGate.Start, static () => "core-for-tests", timeout ?? TimeSpan.FromSeconds(10));

  private ModuleChannelRouter Router(out string fingerprint, bool granted = false) {
    var directory = Path.Combine(_root.Root, "broker-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    var identity = new BrokerIdentity(directory);
    using var certificate = BrokerTlsAlpnTests.CreateClientCertificate(directory, "client.cer", out var publicPath);
    identity.ApproveClient(publicPath, LABEL);
    var client = Assert.Single(identity.Clients.List());
    if (granted) {
      identity.Clients.Grant(client, FakeModuleRoot.PROTOCOL);
    }

    fingerprint = client.Fingerprint;
    return new ModuleChannelRouter(Catalog(), identity.Clients, Host());
  }

  private static async Task<(NetworkStream Server, NetworkStream Client)> PairAsync() {
    using var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    var client = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
    await client.ConnectAsync(listener.LocalEndpoint, Ct).ConfigureAwait(false);
    var server = await listener.AcceptSocketAsync(Ct).ConfigureAwait(false);
    return (new NetworkStream(server, true), new NetworkStream(client, true));
  }

  private static async Task<string> ReadAsync(Stream stream, int length) {
    var buffer = new byte[length];
    await stream.ReadExactlyAsync(buffer, Ct).ConfigureAwait(false);
    return Encoding.UTF8.GetString(buffer);
  }
}
