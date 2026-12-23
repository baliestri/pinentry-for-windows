// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.ComponentModel;
using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using PinentryForWindows.Contracts.Errors;

namespace PinentryForWindows.Module.Tunnel.Linux;

/// <summary>
///   One local client over one <c>pfw --channel</c>. The channel ends when its stdin does, and its errors go straight
///   to stderr of the tunnel, never to the client.
/// </summary>
[SupportedOSPlatform("linux")]
internal static class ChannelSession {
  private const int BUFFER_SIZE = 4096;
  private readonly static TimeSpan _lastAnswerLimit = TimeSpan.FromSeconds(2);
  private readonly static TimeSpan _exitLimit = TimeSpan.FromSeconds(2);

  public static async Task RunAsync(Socket client, TunnelTarget target, ProcessStartInfo channel,
    CancellationToken ct) {
    channel.RedirectStandardInput = true;
    channel.RedirectStandardOutput = true;
    using var process = Start(channel);
    using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
    var local = new NetworkStream(client, false);
    await using var localScope = local.ConfigureAwait(false);
    var upstream = CopyAsync(local, process.StandardInput.BaseStream, stop.Token);
    var downstream = CopyAsync(process.StandardOutput.BaseStream, local, stop.Token);
    try {
      // An SSH client that leaves gave up on its request, and the broker has to know at once. A gpg one may only have
      // finished sending.
      if (await Task.WhenAny(upstream, downstream).ConfigureAwait(false) == upstream &&
          target is TunnelTarget.Gpg) {
        await Task.WhenAny(downstream, Task.Delay(_lastAnswerLimit, ct)).ConfigureAwait(false);
      }
    }
    finally {
      CloseQuietly(process);
      await EndAsync(process).ConfigureAwait(false);
      await stop.CancelAsync().ConfigureAwait(false);
      await IgnoreAsync(upstream, downstream).ConfigureAwait(false);
    }
  }

  private static Process Start(ProcessStartInfo channel) {
    try { return Process.Start(channel) ?? throw new CodedException(ErrorCode.ExecutablePathUnavailable); }
    catch (Win32Exception error) { throw new CodedException(ErrorCode.ExecutablePathUnavailable, null, error); }
  }

  private static async Task CopyAsync(Stream from, Stream to, CancellationToken ct) {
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

  private static void CloseQuietly(Process process) {
    try { process.StandardInput.Close(); }
    catch (IOException) {
      /* The channel already ended. */
    }
  }

  private static async Task EndAsync(Process process) {
    using var limit = new CancellationTokenSource(_exitLimit);
    try { await process.WaitForExitAsync(limit.Token).ConfigureAwait(false); }
    catch (OperationCanceledException) { process.Kill(true); }
  }

  private static async Task IgnoreAsync(params Task[] copies) {
    try { await Task.WhenAll(copies).WaitAsync(TimeSpan.FromSeconds(1), CancellationToken.None).ConfigureAwait(false); }
    catch (Exception error) when (error is IOException or SocketException or OperationCanceledException
                                    or ObjectDisposedException or TimeoutException) {
      /* The session is over; either side may have left first. */
    }
  }
}
