// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using PinentryForWindows.Broker;

namespace PinentryForWindows.Tests.Broker;

public sealed class GpgExtraSocketConnectorTests {
  [Fact]
  public async Task Connect_reads_socket_file_sends_nonce_and_bridges_bidirectional_bytes() {
    var directory = TestDirectory();
    try {
      using var listener = new TcpListener(IPAddress.Loopback, 0);
      listener.Start();
      var port = ((IPEndPoint)listener.LocalEndpoint).Port;
      var expectedNonce = RandomNumberGenerator.GetBytes(16);

      var socketFile = Path.Combine(directory, "S.gpg-agent.extra");
      var portLine = Encoding.ASCII.GetBytes(port.ToString(CultureInfo.InvariantCulture) + "\n");
      var socketBytes = new byte[portLine.Length + expectedNonce.Length];
      Buffer.BlockCopy(portLine, 0, socketBytes, 0, portLine.Length);
      Buffer.BlockCopy(expectedNonce, 0, socketBytes, portLine.Length, expectedNonce.Length);
      await File.WriteAllBytesAsync(socketFile, socketBytes, TestContext.Current.CancellationToken);

      var receivedNonce = new byte[16];
      var ct = TestContext.Current.CancellationToken;
      var serverTask = RunMockGpgAgentAsync(listener, receivedNonce, ct);

      await using var agentStream = await GpgExtraSocketConnector.ConnectAsync(socketFile, ct);

      var (peerServer, peerClient) = await CreateLoopbackPairAsync(ct);
      await using var peerServerScope = peerServer;
      await using var peerClientScope = peerClient;

      var bridgeTask = RawStreamBridge.RunAsync(peerServer, agentStream, ct);

      var greeting = new byte["OK Pleased to meet you\n".Length];
      await peerClient.ReadExactlyAsync(greeting, ct);
      Assert.Equal("OK Pleased to meet you\n", Encoding.ASCII.GetString(greeting));

      await peerClient.WriteAsync("BYE\n"u8.ToArray(), ct);
      await peerClient.FlushAsync(ct);

      var closing = new byte["OK closing connection\n".Length];
      await peerClient.ReadExactlyAsync(closing, ct);
      Assert.Equal("OK closing connection\n", Encoding.ASCII.GetString(closing));

      peerClient.Socket.Shutdown(SocketShutdown.Both);
      await Task.WhenAll(serverTask, bridgeTask).WaitAsync(TimeSpan.FromSeconds(5), ct);

      Assert.Equal(expectedNonce, receivedNonce);
    }
    finally { Directory.Delete(directory, true); }
  }

  [Fact]
  public void ParseSocketFile_rejects_malformed_inputs() {
    Assert.Throws<InvalidDataException>(() => GpgExtraSocketConnector.ParseSocketFile([]));
    Assert.Throws<InvalidDataException>(() => GpgExtraSocketConnector.ParseSocketFile("12345"u8));
    Assert.Throws<InvalidDataException>(() => GpgExtraSocketConnector.ParseSocketFile("0\n0123456789abcdef"u8));
    Assert.Throws<InvalidDataException>(() => GpgExtraSocketConnector.ParseSocketFile("70000\n0123456789abcdef"u8));
    Assert.Throws<InvalidDataException>(() => GpgExtraSocketConnector.ParseSocketFile("12345\nshort"u8));
    Assert.Throws<InvalidDataException>(() => GpgExtraSocketConnector.ParseSocketFile(new byte[100]));
  }

  private static async Task RunMockGpgAgentAsync(TcpListener listener, byte[] receivedNonce, CancellationToken ct) {
    using var serverSocket = await listener.AcceptSocketAsync(ct).ConfigureAwait(false);
    var serverStream = new NetworkStream(serverSocket, false);
    await using var scope = serverStream.ConfigureAwait(false);
    await serverStream.ReadExactlyAsync(receivedNonce, ct).ConfigureAwait(false);

    await serverStream.WriteAsync("OK Pleased to meet you\n"u8.ToArray(), ct).ConfigureAwait(false);
    await serverStream.FlushAsync(ct).ConfigureAwait(false);

    var command = new byte[4];
    await serverStream.ReadExactlyAsync(command, ct).ConfigureAwait(false);
    Assert.Equal("BYE\n", Encoding.ASCII.GetString(command));
    await serverStream.WriteAsync("OK closing connection\n"u8.ToArray(), ct).ConfigureAwait(false);
    await serverStream.FlushAsync(ct).ConfigureAwait(false);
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

  private static string TestDirectory() {
    var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
    var directory = Path.Combine(root, "artifacts", "tests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    return directory;
  }
}
