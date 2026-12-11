// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Text;
using PinentryForWindows.Relay.Relay;
using PinentryForWindows.Relay.Security;

namespace PinentryForWindows.Relay.Tests;

public sealed class AgentSocketRelayTests {
  [Fact]
  public void ValidateSocketPath_rejects_mnt_and_relative_paths() {
    if (!OperatingSystem.IsLinux()) {
      return;
    }

    RunValidateSocketPathAssertions();
  }

  [Fact]
  public async Task Unix_socket_listener_enforces_0600_recovers_stale_socket_and_forwards_bytes() {
    if (!OperatingSystem.IsLinux()) {
      return;
    }

    await RunLinuxUnixSocketTestAsync(TestContext.Current.CancellationToken);
  }

  [SupportedOSPlatform("linux")]
  private static void RunValidateSocketPathAssertions() {
    Assert.Throws<ArgumentException>(() => AgentSocketRelay.ValidateSocketPath("relative/S.gpg-agent"));
    Assert.Throws<UnauthorizedAccessException>(() => AgentSocketRelay.ValidateSocketPath("/mnt/c/temp/S.gpg-agent"));
    Assert.Throws<UnauthorizedAccessException>(() => AgentSocketRelay.ValidateSocketPath("/mnt"));
    AgentSocketRelay.ValidateSocketPath("/run/user/1000/pfw/S.gpg-agent");
  }

  [SupportedOSPlatform("linux")]
  private static async Task RunLinuxUnixSocketTestAsync(CancellationToken ct) {
    var baseDirectory = Path.Combine(Path.GetTempPath(), "pfw-agent-relay-" + Guid.NewGuid().ToString("N"));
    var relayDirectory = Path.Combine(baseDirectory, "identity");
    var socketPath = Path.Combine(baseDirectory, "run", "S.gpg-agent");
    Directory.CreateDirectory(Path.GetDirectoryName(socketPath)!);
    await File.WriteAllTextAsync(socketPath, "stale", ct).ConfigureAwait(false);

    try {
      var identity = new RelayIdentity(relayDirectory);
      identity.Create();

      using var echoListener = new TcpListener(IPAddress.Loopback, 0);
      echoListener.Start();
      var echoPort = ((IPEndPoint)echoListener.LocalEndpoint).Port;
      var echoTask = RunMockBrokerAsync(echoListener, ct);

      using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
      var relayTask = AgentSocketRelay.RunAsync(identity, socketPath, stop.Token, async token =>
      {
        var tcp = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        await tcp.ConnectAsync(IPAddress.Loopback, echoPort, token).ConfigureAwait(false);
        return new NetworkStream(tcp, true);
      });

      await ExerciseUnixSocketAsync(identity, socketPath, ct).ConfigureAwait(false);

      await echoTask.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
      await stop.CancelAsync().ConfigureAwait(false);
      await relayTask.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
      Assert.False(File.Exists(socketPath));
    }
    finally {
      if (Directory.Exists(baseDirectory)) {
        Directory.Delete(baseDirectory, true);
      }
    }
  }

  [SupportedOSPlatform("linux")]
  private static async Task ExerciseUnixSocketAsync(RelayIdentity identity, string socketPath, CancellationToken ct) {
    var deadline = DateTime.UtcNow.AddSeconds(5);
    while (DateTime.UtcNow < deadline) {
      if (!File.Exists(socketPath) ||
          (File.GetUnixFileMode(socketPath) & (UnixFileMode.GroupRead | UnixFileMode.OtherRead)) != UnixFileMode.None) {
        await Task.Delay(50, ct).ConfigureAwait(false);
        continue;
      }

      try {
        using var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        await client.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), ct).ConfigureAwait(false);

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(socketPath));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
          AgentSocketRelay.RunAsync(identity, socketPath, ct)).ConfigureAwait(false);

        var stream = new NetworkStream(client, false);
        await using var streamScope = stream.ConfigureAwait(false);

        var greeting = new byte["OK Pleased to meet you\n".Length];
        await stream.ReadExactlyAsync(greeting, ct).ConfigureAwait(false);
        Assert.Equal("OK Pleased to meet you\n", Encoding.ASCII.GetString(greeting));

        await stream.WriteAsync("BYE\n"u8.ToArray(), ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);

        var closing = new byte["OK closing\n".Length];
        await stream.ReadExactlyAsync(closing, ct).ConfigureAwait(false);
        Assert.Equal("OK closing\n", Encoding.ASCII.GetString(closing));
        return;
      }
      catch (SocketException) {
        await Task.Delay(50, ct).ConfigureAwait(false);
      }
    }

    Assert.Fail("Relay agent Unix socket did not become ready in time.");
  }

  private static async Task RunMockBrokerAsync(TcpListener listener, CancellationToken ct) {
    using var serverSocket = await listener.AcceptSocketAsync(ct).ConfigureAwait(false);
    var stream = new NetworkStream(serverSocket, false);
    await using var scope = stream.ConfigureAwait(false);
    await stream.WriteAsync("OK Pleased to meet you\n"u8.ToArray(), ct).ConfigureAwait(false);
    await stream.FlushAsync(ct).ConfigureAwait(false);

    var received = new byte[4];
    await stream.ReadExactlyAsync(received, ct).ConfigureAwait(false);
    Assert.Equal("BYE\n", Encoding.ASCII.GetString(received));
    await stream.WriteAsync("OK closing\n"u8.ToArray(), ct).ConfigureAwait(false);
    await stream.FlushAsync(ct).ConfigureAwait(false);
  }
}
