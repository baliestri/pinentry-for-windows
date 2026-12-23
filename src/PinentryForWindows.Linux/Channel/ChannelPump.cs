// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Contracts.Errors;

namespace PinentryForWindows.Linux.Channel;

/// <summary>
///   Copies stdin to the broker and the broker to stdout until either side ends. TLS has no half-close here, so the
///   end of stdin ends the channel. A broker that closes before sending anything refused the session.
/// </summary>
/// <remarks>
///   Two limits that module protocols must handle. A module has to keep stdin open until it has read the whole answer,
///   because bytes still on their way from the broker are dropped when stdin ends. And a connection lost after the
///   first byte can look like an orderly end, so each protocol has to mark where its own messages end.
/// </remarks>
internal static class ChannelPump {
  private const int BUFFER_SIZE = 16 * 1024;

  public static async Task RunAsync(Stream input, Stream output, Stream channel, CancellationToken ct) {
    using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
    var upstream = CopyAsync(input, channel, stop.Token);
    var downstream = CopyAsync(channel, output, stop.Token);
    var first = await Task.WhenAny(upstream, downstream).ConfigureAwait(false);
    await stop.CancelAsync().ConfigureAwait(false);
    long copied;
    try { copied = await first.ConfigureAwait(false); }
    catch (IOException error) { throw new CodedException(ErrorCode.ConnectionLost, null, error); }

    ct.ThrowIfCancellationRequested();
    if (first == downstream &&
        copied == 0) {
      throw new CodedException(ErrorCode.BrokerClosedConnection);
    }
  }

  /// <summary>Copies until <paramref name="from" /> ends and returns how many bytes went through.</summary>
  private static async Task<long> CopyAsync(Stream from, Stream to, CancellationToken ct) {
    var buffer = new byte[BUFFER_SIZE];
    long copied = 0;
    int read;
    while ((read = await from.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0) {
      copied += read;
      await to.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
      await to.FlushAsync(ct).ConfigureAwait(false);
    }

    return copied;
  }
}
