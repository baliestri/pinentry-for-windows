// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Net.Sockets;
using System.Runtime.Versioning;
using PinentryForWindows.Module.Tunnel.Linux;

namespace PinentryForWindows.Module.Tunnel.Tests.Linux;

public sealed class GnuPgForwardingTests {
  [Fact]
  public async Task Gpg_is_linked_to_the_tunnel_only_in_forwarding_mode_and_never_over_a_live_agent() {
    if (OperatingSystem.IsLinux()) {
      await RunForwardingAssertionsAsync(TestContext.Current.CancellationToken);
    }
  }

  [SupportedOSPlatform("linux")]
  private static async Task RunForwardingAssertionsAsync(CancellationToken ct) {
    var directory = Directory.CreateTempSubdirectory("pfw-gpg-").FullName;
    try {
      var tunnelSocket = Path.Combine(directory, "tunnel.sock");
      var agentSocket = Path.Combine(directory, "S.gpg-agent");
      var agentConfig = Path.Combine(directory, "gpg-agent.conf");
      await File.WriteAllTextAsync(agentConfig, "no-autostart\ndefault-cache-ttl 60\n", ct).ConfigureAwait(false);

      Assert.True(GnuPgForwarding.HasMisplacedNoAutostart(directory));
      await GnuPgForwarding.MoveNoAutostartAsync(directory, ct).ConfigureAwait(false);
      Assert.True(GnuPgForwarding.IsForwardingMode(directory));
      Assert.False(GnuPgForwarding.HasMisplacedNoAutostart(directory));
      Assert.Contains("default-cache-ttl 60", await File.ReadAllTextAsync(agentConfig, ct).ConfigureAwait(false),
        StringComparison.Ordinal);

      Assert.Equal(GnuPgForwarding.LinkState.Missing, GnuPgForwarding.Inspect(agentSocket, tunnelSocket));
      Assert.True(GnuPgForwarding.TryLink(agentSocket, tunnelSocket));
      Assert.Equal(GnuPgForwarding.LinkState.Linked, GnuPgForwarding.Inspect(agentSocket, tunnelSocket));

      var otherTunnel = Path.Combine(directory, "other.sock");
      Assert.Equal(GnuPgForwarding.LinkState.PointsElsewhere, GnuPgForwarding.Inspect(agentSocket, otherTunnel));
      using (var serving = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified)) {
        serving.Bind(new UnixDomainSocketEndPoint(tunnelSocket));
        serving.Listen(1);
        Assert.False(GnuPgForwarding.TryLink(agentSocket, otherTunnel));
        Assert.Equal(GnuPgForwarding.LinkState.Linked, GnuPgForwarding.Inspect(agentSocket, tunnelSocket));
      }

      File.Delete(agentSocket);
      using var localAgent = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
      localAgent.Bind(new UnixDomainSocketEndPoint(agentSocket));
      localAgent.Listen(1);
      Assert.False(GnuPgForwarding.TryLink(agentSocket, tunnelSocket));
      Assert.Equal(GnuPgForwarding.LinkState.Occupied, GnuPgForwarding.Inspect(agentSocket, tunnelSocket));
    }
    finally { Directory.Delete(directory, true); }
  }
}
