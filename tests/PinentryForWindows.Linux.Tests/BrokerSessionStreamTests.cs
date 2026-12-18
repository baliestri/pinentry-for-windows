// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Net.Sockets;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Linux.Relay;
using PinentryForWindows.Tests.Shared;

namespace PinentryForWindows.Linux.Tests;

public sealed class BrokerSessionStreamTests {
  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public async Task Connection_closed_before_the_greeting_is_a_refusal(bool reset) {
    await using var session = new BrokerSessionStream(new ScriptedStream([], reset));
    await ErrorAssert.ThrowsAsync(ErrorCode.BrokerClosedConnection, () => ReadAsync(session));
  }

  [Fact]
  public async Task Failed_write_before_the_greeting_is_a_refusal() {
    await using var session = new BrokerSessionStream(new ScriptedStream([], true));
    await ErrorAssert.ThrowsAsync(ErrorCode.BrokerClosedConnection,
      () => session.WriteAsync("GETINFO\n"u8.ToArray(), TestContext.Current.CancellationToken).AsTask());
  }

  [Fact]
  public async Task Failure_after_the_greeting_is_a_lost_connection() {
    await using var session = new BrokerSessionStream(new ScriptedStream("OK"u8.ToArray(), true));
    Assert.Equal(2, await ReadAsync(session));
    await ErrorAssert.ThrowsAsync(ErrorCode.ConnectionLost, () => ReadAsync(session));
  }

  [Fact]
  public async Task Orderly_end_after_the_greeting_is_not_an_error() {
    await using var session = new BrokerSessionStream(new ScriptedStream("OK"u8.ToArray(), false));
    Assert.Equal(2, await ReadAsync(session));
    Assert.Equal(0, await ReadAsync(session));
  }

  private static async Task<int> ReadAsync(Stream stream)
    => await stream.ReadAsync(new byte[16], TestContext.Current.CancellationToken).ConfigureAwait(false);

  /// <summary>Delivers the given bytes, then ends in order or like a reset connection.</summary>
  private sealed class ScriptedStream(byte[] content, bool reset) : MemoryStream(content) {
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
      => reset && Position == Length
        ? ValueTask.FromException<int>(new IOException("reset", new SocketException()))
        : base.ReadAsync(buffer, cancellationToken);

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
      => reset
        ? ValueTask.FromException(new IOException("reset", new SocketException()))
        : base.WriteAsync(buffer, cancellationToken);
  }
}
