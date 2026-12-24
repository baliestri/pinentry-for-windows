// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Net;
using System.Net.Sockets;
using System.Text;
using PinentryForWindows.Module.Tunnel.Windows;

namespace PinentryForWindows.Module.Tunnel.Tests.Windows;

public sealed class RawStreamBridgeTests {
  private readonly static TimeSpan _limit = TimeSpan.FromSeconds(5);

  [Fact]
  public async Task Bytes_go_both_ways_until_the_agent_hangs_up() {
    var ct = TestContext.Current.CancellationToken;
    var (peerServer, peerClient) = await CreateLoopbackPairAsync(ct);
    var (agentStream, agent) = await CreateLoopbackPairAsync(ct);
    await using var peerServerScope = peerServer;
    await using var peerClientScope = peerClient;
    await using var agentStreamScope = agentStream;
    var bridge = RawStreamBridge.RunAsync(peerServer, peerServer, agentStream, ct);

    await agent.WriteAsync("OK Pleased to meet you\n"u8.ToArray(), ct);
    Assert.Equal("OK Pleased to meet you\n", await ReadAsync(peerClient, 23, ct));
    await peerClient.WriteAsync("BYE\n"u8.ToArray(), ct);
    Assert.Equal("BYE\n", await ReadAsync(agent, 4, ct));
    await agent.WriteAsync("OK closing connection\n"u8.ToArray(), ct);
    await agent.DisposeAsync();

    // The client is still connected, as stdin of the module would be.
    await bridge.WaitAsync(_limit, ct);
    Assert.Equal("OK closing connection\n", await ReadAsync(peerClient, 22, ct));
  }

  [Fact]
  public async Task Last_answer_arrives_after_the_client_stops_sending() {
    var ct = TestContext.Current.CancellationToken;
    var (agentStream, agent) = await CreateLoopbackPairAsync(ct);
    await using var agentStreamScope = agentStream;
    using var input = new MemoryStream("BYE\n"u8.ToArray());
    using var output = new MemoryStream();
    var bridge = RawStreamBridge.RunAsync(input, output, agentStream, ct);

    Assert.Equal("BYE\n", await ReadAsync(agent, 4, ct));
    Assert.Equal(0, await agent.ReadAsync(new byte[1], ct));
    await agent.WriteAsync("OK\n"u8.ToArray(), ct);
    await agent.DisposeAsync();
    await bridge.WaitAsync(_limit, ct);
    Assert.Equal("OK\n", Encoding.ASCII.GetString(output.ToArray()));
  }

  [Fact]
  public async Task Silent_agent_does_not_hold_a_session_the_client_left() {
    var ct = TestContext.Current.CancellationToken;
    var (agentStream, agent) = await CreateLoopbackPairAsync(ct);
    await using var agentStreamScope = agentStream;
    await using var agentScope = agent;
    using var input = new MemoryStream();
    using var output = new MemoryStream();
    await RawStreamBridge.RunAsync(input, output, agentStream, ct).WaitAsync(_limit, ct);
  }

  private static async Task<string> ReadAsync(NetworkStream stream, int count, CancellationToken ct) {
    var buffer = new byte[count];
    await stream.ReadExactlyAsync(buffer, ct).ConfigureAwait(false);
    return Encoding.ASCII.GetString(buffer);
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
}
