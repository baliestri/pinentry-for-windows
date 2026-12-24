// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.Versioning;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Module.Tunnel.Linux;
using PinentryForWindows.Tests.Shared;

namespace PinentryForWindows.Module.Tunnel.Tests.Linux;

public sealed class TunnelRelayTests {
  private readonly static byte[] _message = [0, 0, 0, 1, 11];

  [Fact]
  public async Task Each_target_has_a_private_socket_that_carries_bytes_both_ways() {
    if (OperatingSystem.IsLinux()) {
      await InDirectoryAsync(ForwardAsync);
    }
  }

  [Fact]
  public async Task Failing_to_open_one_socket_leaves_none_behind() {
    if (OperatingSystem.IsLinux()) {
      await InDirectoryAsync(FailOnSecondSocketAsync);
    }
  }

  [Fact]
  public async Task Stale_socket_file_is_replaced() {
    if (OperatingSystem.IsLinux()) {
      await InDirectoryAsync(ReplaceStaleAsync);
    }
  }

  [Fact]
  public async Task Channel_that_fails_closes_the_client() {
    if (OperatingSystem.IsLinux()) {
      await InDirectoryAsync(FailingChannelAsync);
    }
  }

  [Fact]
  public async Task Last_gpg_answer_arrives_after_the_client_stops_sending() {
    if (OperatingSystem.IsLinux()) {
      await InDirectoryAsync(LastAnswerAsync);
    }
  }

  [Fact]
  public async Task Ssh_client_that_leaves_ends_the_channel_at_once() {
    if (OperatingSystem.IsLinux()) {
      await InDirectoryAsync(LeavingSshClientAsync);
    }
  }

  [Fact]
  public async Task Channel_that_ignores_the_end_of_the_client_is_stopped() {
    if (OperatingSystem.IsLinux()) {
      await InDirectoryAsync(StubbornChannelAsync);
    }
  }

  [Theory]
  [InlineData("relative/S.gpg-agent")]
  [InlineData("/mnt/c/S.gpg-agent")]
  [InlineData("/mnt")]
  public void Sockets_outside_the_linux_filesystem_are_refused(string path) {
    if (OperatingSystem.IsLinux()) {
      AssertRefused(path);
    }
  }

  [Fact]
  public void Directory_prefers_the_runtime_directory_and_never_uses_mnt() {
    if (OperatingSystem.IsLinux()) {
      Assert.Equal("/run/user/1000/pfw", TunnelSockets.DefaultDirectory("/run/user/1000", 1000));
      Assert.Equal("/tmp/pfw-1000", TunnelSockets.DefaultDirectory(string.Empty, 1000));
      Assert.Equal("/tmp/pfw-1000", TunnelSockets.DefaultDirectory("/mnt/c/temp", 1000));
    }
  }

  [SupportedOSPlatform("linux")]
  private static void AssertRefused(string path)
    => ErrorAssert.Throws(ErrorCode.SocketPathInvalid, () => TunnelSockets.Validate(path));

  [SupportedOSPlatform("linux")]
  private static async Task ForwardAsync(string directory, CancellationToken ct) {
    using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
    var endpoints = Endpoints(directory);
    var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var relay = TunnelRelay.RunAsync(endpoints, static _ => new ProcessStartInfo("/bin/cat"), Ready(ready), stop.Token);
    await ready.Task.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);

    foreach (var (_, path) in endpoints) {
      Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
      using var client = await ConnectAsync(path, ct).ConfigureAwait(false);
      await client.SendAsync(_message, ct).ConfigureAwait(false);
      var received = new byte[_message.Length];
      var stream = new NetworkStream(client, false);
      await using var scope = stream.ConfigureAwait(false);
      await stream.ReadExactlyAsync(received, ct).ConfigureAwait(false);
      Assert.Equal(_message, received);
    }

    await stop.CancelAsync().ConfigureAwait(false);
    await relay.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
    Assert.All(endpoints, static endpoint => Assert.False(File.Exists(endpoint.Path)));
  }

  [SupportedOSPlatform("linux")]
  private static async Task FailOnSecondSocketAsync(string directory, CancellationToken ct) {
    var endpoints = Endpoints(directory);
    using var other = Listen(endpoints[1].Path);
    await ErrorAssert.ThrowsAsync(ErrorCode.SocketInUse, () => TunnelRelay.RunAsync(endpoints,
      static _ => new ProcessStartInfo("/bin/cat"), static _ => Task.CompletedTask, ct)).ConfigureAwait(false);
    Assert.False(File.Exists(endpoints[0].Path));
    Assert.True(File.Exists(endpoints[1].Path));
  }

  [SupportedOSPlatform("linux")]
  private static async Task ReplaceStaleAsync(string directory, CancellationToken ct) {
    var endpoints = Endpoints(directory);
    // Disposing a socket removes the file it was bound to. Renamed first, the file stays, as after a killed tunnel.
    var bound = Path.Combine(directory, "bound.sock");
    using (Listen(bound)) {
      File.Move(bound, endpoints[0].Path);
    }

    Assert.True(File.Exists(endpoints[0].Path));
    using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
    var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var relay = TunnelRelay.RunAsync(endpoints, static _ => new ProcessStartInfo("/bin/cat"), Ready(ready), stop.Token);
    await ready.Task.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
    Assert.True(TunnelSockets.IsListening(endpoints[0].Path));
    await stop.CancelAsync().ConfigureAwait(false);
    await relay.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
  }

  [SupportedOSPlatform("linux")]
  private static async Task FailingChannelAsync(string directory, CancellationToken ct) {
    using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
    var endpoints = Endpoints(directory);
    var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var relay = TunnelRelay.RunAsync(endpoints, static _ => new ProcessStartInfo("/bin/false"), Ready(ready),
      stop.Token);
    await ready.Task.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
    using var client = await ConnectAsync(endpoints[0].Path, ct).ConfigureAwait(false);
    await client.SendAsync(_message, ct).ConfigureAwait(false);
    using var soon = CancellationTokenSource.CreateLinkedTokenSource(ct);
    soon.CancelAfter(TimeSpan.FromSeconds(3));
    var received = 0;
    try { received = await client.ReceiveAsync(new byte[1], soon.Token).ConfigureAwait(false); }
    catch (SocketException) {
      // Closing with unread bytes resets the connection, which ends the client as well.
    }

    Assert.Equal(0, received);
    Assert.False(relay.IsCompleted);
    await stop.CancelAsync().ConfigureAwait(false);
    await relay.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
  }

  [SupportedOSPlatform("linux")]
  private static async Task LastAnswerAsync(string directory, CancellationToken ct) {
    // Answers only after the end of the input would have been seen.
    using var pair = await ConnectedPairAsync(directory, ct).ConfigureAwait(false);
    var session = ChannelSession.RunAsync(pair.Served, TunnelTarget.Gpg, Shell("read -r line; sleep 0.5; echo last"),
      ct);
    var stream = new NetworkStream(pair.Client, false);
    await using var scope = stream.ConfigureAwait(false);
    await stream.WriteAsync("BYE\n"u8.ToArray(), ct).ConfigureAwait(false);
    pair.Client.Shutdown(SocketShutdown.Send);
    var received = new byte[5];
    await stream.ReadExactlyAsync(received, ct).ConfigureAwait(false);
    Assert.Equal("last\n"u8.ToArray(), received);
    await session.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
  }

  [SupportedOSPlatform("linux")]
  private static async Task LeavingSshClientAsync(string directory, CancellationToken ct) {
    using var pair = await ConnectedPairAsync(directory, ct).ConfigureAwait(false);
    var ended = Path.Combine(directory, "ended");
    var session = ChannelSession.RunAsync(pair.Served, TunnelTarget.Ssh, Shell($"cat >/dev/null; touch '{ended}'"), ct);
    await pair.Client.SendAsync(_message, ct).ConfigureAwait(false);
    pair.Client.Close();
    var clock = Stopwatch.StartNew();
    await session.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
    Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1.5));
    Assert.True(File.Exists(ended));
  }

  [SupportedOSPlatform("linux")]
  private static async Task StubbornChannelAsync(string directory, CancellationToken ct) {
    using var pair = await ConnectedPairAsync(directory, ct).ConfigureAwait(false);
    var session = ChannelSession.RunAsync(pair.Served, TunnelTarget.Ssh, new ProcessStartInfo("/bin/sleep", ["60"]),
      ct);
    pair.Client.Close();
    await session.WaitAsync(TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
  }

  private static ProcessStartInfo Shell(string script)
    => new("/bin/sh", ["-c", script]);

  private static async Task<SocketPair> ConnectedPairAsync(string directory, CancellationToken ct) {
    var path = Path.Combine(directory, "pair.sock");
    using var listener = Listen(path);
    var client = await ConnectAsync(path, ct).ConfigureAwait(false);
    return new SocketPair(client, await listener.AcceptAsync(ct).ConfigureAwait(false));
  }

  private static Func<CancellationToken, Task> Ready(TaskCompletionSource ready)
    => _ =>
    {
      ready.SetResult();
      return Task.CompletedTask;
    };

  [SupportedOSPlatform("linux")]
  private static (TunnelTarget Target, string Path)[] Endpoints(string directory)
    => Enum.GetValues<TunnelTarget>().Select(target => (target, TunnelSockets.PathFor(directory, target))).ToArray();

  private static Socket Listen(string path) {
    var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
    socket.Bind(new UnixDomainSocketEndPoint(path));
    socket.Listen(1);
    return socket;
  }

  private static async Task<Socket> ConnectAsync(string path, CancellationToken ct) {
    var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
    await client.ConnectAsync(new UnixDomainSocketEndPoint(path), ct).ConfigureAwait(false);
    return client;
  }

  private static async Task InDirectoryAsync(Func<string, CancellationToken, Task> testAsync) {
    var directory = Directory.CreateTempSubdirectory("pfw-tunnel-").FullName;
    try { await testAsync(directory, TestContext.Current.CancellationToken).ConfigureAwait(false); }
    finally { Directory.Delete(directory, true); }
  }

  private sealed record SocketPair(Socket Client, Socket Served) : IDisposable {
    public void Dispose() {
      Client.Dispose();
      Served.Dispose();
    }
  }
}
