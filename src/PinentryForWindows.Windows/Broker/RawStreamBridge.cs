// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Net.Sockets;
using System.Security.Cryptography;

namespace PinentryForWindows.Windows.Broker;

internal static class RawStreamBridge {
  private const int BUFFER_SIZE = 4096;

  public static async Task RunAsync(Stream peer, Stream target, CancellationToken ct) {
    using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
    var peerToTarget = PumpAsync(peer, target, true, linked.Token);
    var targetToPeer = PumpAsync(target, peer, false, linked.Token);

    try {
      var first = await Task.WhenAny(peerToTarget, targetToPeer).ConfigureAwait(false);
      await first.ConfigureAwait(false);

      if (first == peerToTarget) {
        // Peer closed cleanly; allow target to flush any final response before tearing down.
        try { await targetToPeer.WaitAsync(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false); }
        catch (Exception error) when (error is OperationCanceledException or TimeoutException or IOException
                                        or SocketException or ObjectDisposedException) { }
      }
    }
    finally {
      await linked.CancelAsync().ConfigureAwait(false);
      try {
        await Task.WhenAll(peerToTarget, targetToPeer).WaitAsync(TimeSpan.FromSeconds(1), CancellationToken.None)
          .ConfigureAwait(false);
      }
      catch (Exception error) when (error is OperationCanceledException or TimeoutException or IOException
                                      or SocketException or ObjectDisposedException) { }
    }
  }

  private static async Task PumpAsync(Stream source, Stream destination, bool shutdownSendOnEof, CancellationToken ct) {
    var buffer = new byte[BUFFER_SIZE];
    try {
      while (true) {
        var count = await source.ReadAsync(buffer, ct).ConfigureAwait(false);
        if (count == 0) {
          if (shutdownSendOnEof &&
              destination is NetworkStream networkStream) {
            try { networkStream.Socket.Shutdown(SocketShutdown.Send); }
            catch (Exception error) when (error is SocketException or ObjectDisposedException) { }
          }

          break;
        }

        await destination.WriteAsync(buffer.AsMemory(0, count), ct).ConfigureAwait(false);
        await destination.FlushAsync(ct).ConfigureAwait(false);
      }
    }
    finally { CryptographicOperations.ZeroMemory(buffer); }
  }
}
