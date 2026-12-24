// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Module.Tunnel.Windows;
using PinentryForWindows.Tests.Shared;

namespace PinentryForWindows.Module.Tunnel.Tests.Windows;

public sealed class SshAgentBridgeTests {
  private readonly static byte[] _failure = [0, 0, 0, 1, 5];
  private readonly static byte[] _listKeys = [0, 0, 0, 1, 11];
  private readonly static byte[] _answer = [0, 0, 0, 5, 12, 0, 0, 0, 0];

  public static TheoryData<byte[]> ForwardedBodies { get; } = new() {
    new byte[] { 11 },
    new byte[] { 13, 1, 2, 3 },
    Extension("session-bind@openssh.com")
  };

  public static TheoryData<byte[]> RefusedBodies { get; } = new() {
    Array.Empty<byte>(),
    new byte[] { 1 }, // SSH-1 request for identities.
    new byte[] { 17, 1 }, // Add identity.
    new byte[] { 18 }, // Remove identity.
    new byte[] { 19 }, // Remove all identities.
    new byte[] { 20 }, // Add smartcard key.
    new byte[] { 22 }, // Lock.
    new byte[] { 23 }, // Unlock.
    new byte[] { 25 }, // Add constrained identity.
    new byte[] { 27 },
    new byte[] { 27, 0, 0, 0, 24, 1 },
    new byte[] { 27, 255, 255, 255, 255 },
    Extension("query"),
    Extension("session-bind@openssh.com.example")
  };

  [Theory]
  [MemberData(nameof(ForwardedBodies))]
  public void Listing_signing_and_session_bind_are_forwarded(byte[] body)
    => Assert.True(SshAgentBridge.IsAllowed(body));

  [Theory]
  [MemberData(nameof(RefusedBodies))]
  public void Every_other_request_is_refused(byte[] body)
    => Assert.False(SshAgentBridge.IsAllowed(body));

  [Fact]
  public async Task Refused_request_gets_a_failure_and_never_reaches_the_agent() {
    await using var session = await BridgeSession.StartAsync();
    await session.Client.WriteAsync(new byte[] { 0, 0, 0, 2, 17, 9 }, session.Token);
    Assert.Equal(_failure, await session.ReadClientAsync(_failure.Length));

    // The next allowed request is the first thing the agent sees.
    await session.Client.WriteAsync(_listKeys, session.Token);
    Assert.Equal(_listKeys, await session.ReadAgentAsync(_listKeys.Length));
    await session.Agent.WriteAsync(_answer, session.Token);
    Assert.Equal(_answer, await session.ReadClientAsync(_answer.Length));

    session.Client.Socket.Shutdown(SocketShutdown.Send);
    await session.Bridge.WaitAsync(session.Token);
    Assert.Equal(0, session.Agent.Socket.Available);
  }

  [Fact]
  public async Task Requests_sent_together_are_answered_in_order() {
    await using var session = await BridgeSession.StartAsync();
    byte[] sign = [0, 0, 0, 2, 13, 7];
    await session.Client.WriteAsync(_listKeys.Concat(sign).ToArray(), session.Token);

    Assert.Equal(_listKeys, await session.ReadAgentAsync(_listKeys.Length));
    Assert.False(session.Agent.Socket.Poll(TimeSpan.FromMilliseconds(100), SelectMode.SelectRead));
    await session.Agent.WriteAsync(_answer, session.Token);
    Assert.Equal(_answer, await session.ReadClientAsync(_answer.Length));
    Assert.Equal(sign, await session.ReadAgentAsync(sign.Length));
    await session.Agent.WriteAsync(_failure, session.Token);
    Assert.Equal(_failure, await session.ReadClientAsync(_failure.Length));
  }

  [Fact]
  public async Task Client_leaving_during_a_signature_ends_the_session() {
    await using var session = await BridgeSession.StartAsync();
    byte[] sign = [0, 0, 0, 2, 13, 7];
    await session.Client.WriteAsync(sign, session.Token);
    Assert.Equal(sign, await session.ReadAgentAsync(sign.Length));

    session.Client.Socket.Shutdown(SocketShutdown.Both);
    await session.Bridge.WaitAsync(session.Token);
  }

  [Theory]
  [InlineData(new byte[0])]
  [InlineData(new byte[] { 0, 0 })] // The client also breaks off while sending its next request.
  public async Task Client_leaving_during_a_signature_waits_for_the_agent_to_answer(byte[] leftover) {
    var ct = TestContext.Current.CancellationToken;
    using var input = new MemoryStream([0, 0, 0, 2, 13, 7, .. leftover]);
    using var output = new MemoryStream();
    var answer = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);

    var bridge = SshAgentBridge.RunAsync(input, output, (_, _) => answer.Task, ct);
    await Task.Delay(TimeSpan.FromMilliseconds(200), ct);
    Assert.False(bridge.IsCompleted);

    answer.SetResult(_answer);
    var error = await Record.ExceptionAsync(() => bridge.WaitAsync(TimeSpan.FromSeconds(5), ct));
    Assert.Equal(leftover.Length > 0, error is EndOfStreamException);
    Assert.Equal(leftover.Length == 0, error is null);
    Assert.Equal(0, output.Length);
  }

  [Theory]
  [InlineData(new byte[] { 0, 0, 0, 0 })]
  [InlineData(new byte[] { 0, 4, 0, 1 })]
  [InlineData(new byte[] { 255, 255, 255, 255 })]
  public async Task Invalid_length_ends_the_session(byte[] header) {
    await using var session = await BridgeSession.StartAsync();
    await session.Client.WriteAsync(header, session.Token);
    await Assert.ThrowsAsync<InvalidDataException>(() => session.Bridge.WaitAsync(session.Token));
    Assert.Equal(0, session.Agent.Socket.Available);
  }

  [Theory]
  [InlineData(new byte[] { 0, 0 })]
  [InlineData(new byte[] { 0, 0, 0, 9, 13, 1 })]
  public async Task Truncated_request_ends_the_session(byte[] request) {
    await using var session = await BridgeSession.StartAsync();
    await session.Client.WriteAsync(request, session.Token);
    session.Client.Socket.Shutdown(SocketShutdown.Send);
    await Assert.ThrowsAsync<EndOfStreamException>(() => session.Bridge.WaitAsync(session.Token));
    Assert.Equal(0, session.Agent.Socket.Available);
  }

  [Fact]
  public async Task Agent_failure_ends_the_session() {
    await using var session = await BridgeSession.StartAsync();
    await session.Client.WriteAsync(_listKeys, session.Token);
    Assert.Equal(_listKeys, await session.ReadAgentAsync(_listKeys.Length));
    session.Agent.Socket.Shutdown(SocketShutdown.Both);
    await ErrorAssert.ThrowsAsync(ErrorCode.SshAgentUnavailable, () => session.Bridge.WaitAsync(session.Token));
  }

  [Fact]
  public async Task Only_accepted_session_binds_are_repeated_before_the_next_request() {
    await using var session = await BridgeSession.StartAsync();
    var body = Extension("session-bind@openssh.com");
    byte[] accepted = [0, 0, 0, (byte)(body.Length + 1), .. body, 1];
    byte[] refused = [0, 0, 0, (byte)(body.Length + 1), .. body, 2];
    byte[] success = [0, 0, 0, 1, 6];

    await session.Client.WriteAsync(accepted, session.Token);
    Assert.Equal(accepted, await session.ReadAgentAsync(accepted.Length));
    await session.Agent.WriteAsync(success, session.Token);
    Assert.Equal(success, await session.ReadClientAsync(success.Length));

    await session.Client.WriteAsync(refused, session.Token);
    Assert.Equal(accepted, await session.ReadAgentAsync(accepted.Length));
    await session.Agent.WriteAsync(success, session.Token);
    Assert.Equal(refused, await session.ReadAgentAsync(refused.Length));
    await session.Agent.WriteAsync(_failure, session.Token);
    Assert.Equal(_failure, await session.ReadClientAsync(_failure.Length));

    await session.Client.WriteAsync(_listKeys, session.Token);
    Assert.Equal(accepted, await session.ReadAgentAsync(accepted.Length));
    await session.Agent.WriteAsync(success, session.Token);
    Assert.Equal(_listKeys, await session.ReadAgentAsync(_listKeys.Length));
    await session.Agent.WriteAsync(_answer, session.Token);
    Assert.Equal(_answer, await session.ReadClientAsync(_answer.Length));
  }

  private static byte[] Extension(string name) {
    var body = new byte[5 + name.Length];
    body[0] = 27;
    BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(1), (uint)name.Length);
    Encoding.ASCII.GetBytes(name, body.AsSpan(5));
    return body;
  }

  private sealed class BridgeSession : IAsyncDisposable {
    private readonly NetworkStream _agentSide;
    private readonly CancellationTokenSource _deadline;
    private readonly NetworkStream _peerSide;

    private BridgeSession(NetworkStream client, NetworkStream peerSide, NetworkStream agentSide, NetworkStream agent) {
      _deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
      _deadline.CancelAfter(TimeSpan.FromSeconds(10));
      (Client, _peerSide, _agentSide, Agent) = (client, peerSide, agentSide, agent);
      Bridge = SshAgentBridge.RunAsync(peerSide, peerSide, ExchangeAsync, _deadline.Token);
    }

    public NetworkStream Client { get; }
    public NetworkStream Agent { get; }
    public Task Bridge { get; }
    public CancellationToken Token => _deadline.Token;

    public async ValueTask DisposeAsync() {
      await _deadline.CancelAsync().ConfigureAwait(false);
      _ = await Record.ExceptionAsync(() => Bridge).ConfigureAwait(false);
      foreach (var stream in new[] { Client, _peerSide, _agentSide, Agent })
        await stream.DisposeAsync().ConfigureAwait(false);
      _deadline.Dispose();
    }

    public static async Task<BridgeSession> StartAsync() {
      var (client, peerSide) = await ConnectAsync().ConfigureAwait(false);
      var (agentSide, agent) = await ConnectAsync().ConfigureAwait(false);
      return new BridgeSession(client, peerSide, agentSide, agent);
    }

    public Task<byte[]> ReadClientAsync(int count)
      => ReadAsync(Client, count);

    public Task<byte[]> ReadAgentAsync(int count)
      => ReadAsync(Agent, count);

    // Stands in for SshAgentConnector, over a socket the test answers.
    private async Task<byte[]> ExchangeAsync(IReadOnlyList<byte[]> messages, CancellationToken ct) {
      byte[]? answer = null;
      foreach (var message in messages) {
        await SshAgentMessage.WriteAsync(_agentSide, message, ct).ConfigureAwait(false);
        answer = await SshAgentMessage.ReadAsync(_agentSide, ct).ConfigureAwait(false);
      }

      return answer ?? throw new CodedException(ErrorCode.SshAgentUnavailable);
    }

    private async Task<byte[]> ReadAsync(NetworkStream stream, int count) {
      var buffer = new byte[count];
      await stream.ReadExactlyAsync(buffer, Token).ConfigureAwait(false);
      return buffer;
    }

    private static async Task<(NetworkStream Near, NetworkStream Far)> ConnectAsync() {
      using var listener = new TcpListener(IPAddress.Loopback, 0);
      listener.Start();
      var near = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
      await near.ConnectAsync(listener.LocalEndpoint, TestContext.Current.CancellationToken).ConfigureAwait(false);
      var far = await listener.AcceptSocketAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
      return (new NetworkStream(near, true), new NetworkStream(far, true));
    }
  }
}
