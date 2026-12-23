// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Module.Tunnel.Windows;
using PinentryForWindows.Tests.Shared;

namespace PinentryForWindows.Module.Tunnel.Tests.Windows;

public sealed class GpgExtraSocketConnectorTests : IDisposable {
  private readonly string _directory = Directory.CreateTempSubdirectory("pfw-tunnel-").FullName;

  private string SocketFile => Path.Combine(_directory, "S.gpg-agent.extra");

  public void Dispose()
    => Directory.Delete(_directory, true);

  [Fact]
  public async Task Connecting_sends_the_nonce_of_the_socket_file() {
    var ct = TestContext.Current.CancellationToken;
    using var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    var nonce = RandomNumberGenerator.GetBytes(16);
    await WriteSocketFileAsync(((IPEndPoint)listener.LocalEndpoint).Port, nonce, ct);

    await using var stream = await GpgExtraSocketConnector.ConnectAsync(SocketFile, ct);
    using var agent = await listener.AcceptTcpClientAsync(ct);
    var received = new byte[nonce.Length];
    await agent.GetStream().ReadExactlyAsync(received, ct);
    Assert.Equal(nonce, received);
  }

  [Fact]
  public async Task Missing_socket_or_agent_is_reported_as_unavailable() {
    var ct = TestContext.Current.CancellationToken;
    await ErrorAssert.ThrowsAsync(ErrorCode.AgentSocketUnavailable,
      () => GpgExtraSocketConnector.ConnectAsync(SocketFile, ct));

    // Bound but not listening: a released port could be taken by another program while the connection is retried.
    using var reserved = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
    reserved.Bind(new IPEndPoint(IPAddress.Loopback, 0));
    await WriteSocketFileAsync(((IPEndPoint)reserved.LocalEndPoint!).Port, new byte[16], ct);
    await ErrorAssert.ThrowsAsync(ErrorCode.AgentSocketUnavailable,
      () => GpgExtraSocketConnector.ConnectAsync(SocketFile, ct));
  }

  [Fact]
  public void ParseSocketFile_rejects_malformed_inputs() {
    AssertInvalid([]);
    AssertInvalid("12345"u8.ToArray());
    AssertInvalid("0\n0123456789abcdef"u8.ToArray());
    AssertInvalid("70000\n0123456789abcdef"u8.ToArray());
    AssertInvalid("12345\nshort"u8.ToArray());
    AssertInvalid(new byte[100]);
  }

  private Task WriteSocketFileAsync(int port, byte[] nonce, CancellationToken ct)
    => File.WriteAllBytesAsync(SocketFile,
      [.. Encoding.ASCII.GetBytes(port.ToString(CultureInfo.InvariantCulture) + "\n"), .. nonce], ct);

  private static void AssertInvalid(byte[] content)
    => ErrorAssert.Throws(ErrorCode.AgentSocketInvalid, () => GpgExtraSocketConnector.ParseSocketFile(content));
}
