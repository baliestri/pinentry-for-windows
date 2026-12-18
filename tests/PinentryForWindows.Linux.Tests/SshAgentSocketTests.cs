// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.Versioning;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Linux.Relay;
using PinentryForWindows.Linux.Security;
using PinentryForWindows.Tests.Shared;

namespace PinentryForWindows.Linux.Tests;

public sealed class SshAgentSocketTests {
  private readonly static byte[] ListKeys = [0, 0, 0, 1, 11];

  [Fact]
  public async Task Ssh_socket_forwards_a_client_that_speaks_first_and_tells_the_broker_when_it_leaves() {
    if (OperatingSystem.IsLinux()) {
      await RunInDirectoryAsync(ForwardAsync);
    }
  }

  [Fact]
  public async Task Failing_to_open_the_ssh_socket_removes_the_gpg_agent_one() {
    if (OperatingSystem.IsLinux()) {
      await RunInDirectoryAsync(FailOnSecondSocketAsync);
    }
  }

  [SupportedOSPlatform("linux")]
  private static async Task ForwardAsync(RelayIdentity identity, string gpgSocket, string sshSocket,
    CancellationToken ct) {
    using var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    var brokerEndpoint = listener.LocalEndpoint;
    var requested =
      new TaskCompletionSource<SslApplicationProtocol>(TaskCreationOptions.RunContinuationsAsynchronously);
    using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
    var relay = AgentSocketRelay.RunAsync(identity, gpgSocket, sshSocket, stop.Token, async (protocol, token) =>
    {
      requested.TrySetResult(protocol);
      var tcp = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
      await tcp.ConnectAsync(brokerEndpoint, token).ConfigureAwait(false);
      return new NetworkStream(tcp, true);
    });

    using (var client = await ConnectAsync(sshSocket, ct).ConfigureAwait(false)) {
      Assert.True(File.Exists(gpgSocket));
      const UnixFileMode OWNER_ONLY = UnixFileMode.UserRead | UnixFileMode.UserWrite;
      Assert.Equal(OWNER_ONLY, File.GetUnixFileMode(sshSocket));
      await client.SendAsync(ListKeys, ct).ConfigureAwait(false);

      using var broker = await listener.AcceptSocketAsync(ct).ConfigureAwait(false);
      Assert.Equal(RelayTls.SshAgentProtocol, await requested.Task.WaitAsync(ct).ConfigureAwait(false));
      var brokerStream = new NetworkStream(broker, false);
      await using var brokerScope = brokerStream.ConfigureAwait(false);
      var received = new byte[ListKeys.Length];
      await brokerStream.ReadExactlyAsync(received, ct).ConfigureAwait(false);
      Assert.Equal(ListKeys, received);

      // The client gives up before any answer, as ssh does on Ctrl+C.
      client.Shutdown(SocketShutdown.Both);
      using var soon = CancellationTokenSource.CreateLinkedTokenSource(ct);
      soon.CancelAfter(TimeSpan.FromSeconds(1));
      Assert.Equal(0, await brokerStream.ReadAsync(received, soon.Token).ConfigureAwait(false));
    }

    await stop.CancelAsync().ConfigureAwait(false);
    await relay.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
    Assert.False(File.Exists(gpgSocket));
    Assert.False(File.Exists(sshSocket));
  }

  [SupportedOSPlatform("linux")]
  private static async Task FailOnSecondSocketAsync(RelayIdentity identity, string gpgSocket, string sshSocket,
    CancellationToken ct) {
    using var other = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
    other.Bind(new UnixDomainSocketEndPoint(sshSocket));
    other.Listen(1);

    await ErrorAssert.ThrowsAsync(ErrorCode.SocketInUse,
      () => AgentSocketRelay.RunAsync(identity, gpgSocket, sshSocket, ct)).ConfigureAwait(false);
    Assert.False(File.Exists(gpgSocket));
    Assert.True(File.Exists(sshSocket));
  }

  private static async Task<Socket> ConnectAsync(string path, CancellationToken ct) {
    var deadline = DateTime.UtcNow.AddSeconds(5);
    while (true) {
      var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
      try {
        await client.ConnectAsync(new UnixDomainSocketEndPoint(path), ct).ConfigureAwait(false);
        return client;
      }
      catch (SocketException) when (DateTime.UtcNow < deadline) {
        client.Dispose();
        await Task.Delay(50, ct).ConfigureAwait(false);
      }
    }
  }

  [SupportedOSPlatform("linux")]
  private static async Task RunInDirectoryAsync(
    Func<RelayIdentity, string, string, CancellationToken, Task> testAsync) {
    var directory = Directory.CreateTempSubdirectory("pfw-ssh-relay-").FullName;
    try {
      var identity = new RelayIdentity(Path.Combine(directory, "identity"));
      identity.Create();
      var gpgSocket = Path.Combine(directory, "run", "S.gpg-agent");
      Directory.CreateDirectory(Path.GetDirectoryName(gpgSocket)!);
      await testAsync(identity, gpgSocket, AgentServiceManager.SshSocketPathFor(gpgSocket),
        TestContext.Current.CancellationToken).ConfigureAwait(false);
    }
    finally { Directory.Delete(directory, true); }
  }
}
