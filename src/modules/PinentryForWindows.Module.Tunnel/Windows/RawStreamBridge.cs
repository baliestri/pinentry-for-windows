// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Net.Sockets;
using System.Security.Cryptography;

namespace PinentryForWindows.Module.Tunnel.Windows;

/// <summary>Copies Assuan bytes between the client and gpg-agent without interpreting them.</summary>
internal static class RawStreamBridge {
  private const int BUFFER_SIZE = 4096;
  private readonly static TimeSpan _lastAnswerLimit = TimeSpan.FromSeconds(2);

  public static async Task RunAsync(Stream input, Stream output, NetworkStream agent, CancellationToken ct) {
    using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
    var toAgent = PumpAsync(input, agent, linked.Token);
    var fromAgent = PumpAsync(agent, output, linked.Token);
    try {
      var first = await Task.WhenAny(toAgent, fromAgent).ConfigureAwait(false);
      await first.ConfigureAwait(false);
      if (first == toAgent) {
        // The client is done sending; the agent may still be writing its last answer.
        agent.Socket.Shutdown(SocketShutdown.Send);
        await fromAgent.WaitAsync(_lastAnswerLimit, ct).ConfigureAwait(false);
      }
    }
    catch (Exception error) when (error is TimeoutException or IOException or SocketException) {
      // Either side can leave at any moment; Assuan marks where its own messages end.
    }
    finally {
      await linked.CancelAsync().ConfigureAwait(false);
      // A read from stdin cannot be cancelled, so it is left to end with the process.
      Observe(toAgent);
      Observe(fromAgent);
    }
  }

  private static void Observe(Task pump)
    => _ = pump.ContinueWith(static ended => _ = ended.Exception, CancellationToken.None,
      TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);

  private static async Task PumpAsync(Stream from, Stream to, CancellationToken ct) {
    var buffer = new byte[BUFFER_SIZE];
    try {
      int count;
      while ((count = await from.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0) {
        await to.WriteAsync(buffer.AsMemory(0, count), ct).ConfigureAwait(false);
        await to.FlushAsync(ct).ConfigureAwait(false);
      }
    }
    finally { CryptographicOperations.ZeroMemory(buffer); }
  }
}
