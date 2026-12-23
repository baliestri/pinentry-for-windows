// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.ComponentModel;
using System.Diagnostics;
using PinentryForWindows.Cli.Modules;
using PinentryForWindows.Contracts.Errors;

namespace PinentryForWindows.Windows.ModuleChannels;

/// <summary>
///   One module process per session: <c>pfw-&lt;module&gt; --pfw-session &lt;alpn&gt; &lt;origin&gt;</c> with the
///   decrypted channel on its stdin and stdout through inherited anonymous pipes. When either side ends, the module's
///   input is closed; a module still running after <paramref name="exitTimeout" /> is killed and reported. Its stderr
///   is discarded, because the broker log keeps only codes.
/// </summary>
internal sealed class ModuleSessionHost(
  Func<ProcessStartInfo, Process?> start,
  Func<string> corePath,
  TimeSpan exitTimeout
) {
  private const int BUFFER_SIZE = 16 * 1024;
  private readonly static TimeSpan _drainLimit = TimeSpan.FromSeconds(1);

  public static TimeSpan DefaultExitTimeout { get; } = TimeSpan.FromSeconds(30);

  public async Task RunAsync(InstalledModule module, string protocol, string originLabel, Stream channel,
    CancellationToken ct) {
    var info = ModuleProcess.CreateStartInfo(module, corePath(), ["--pfw-session", protocol, originLabel]);
    info.RedirectStandardInput = true;
    info.RedirectStandardOutput = true;
    info.RedirectStandardError = true;
    info.CreateNoWindow = true;

    Process? started;
    try { started = start(info); }
    catch (Win32Exception error) { throw new CodedException(ErrorCode.BrokerSessionFailed, null, error); }

    using var process = started ?? throw new CodedException(ErrorCode.BrokerSessionFailed);
    using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
    var diagnostics = process.StandardError.BaseStream.CopyToAsync(Stream.Null, CancellationToken.None);
    var toModule = PumpAsync(channel, process.StandardInput.BaseStream, stop.Token);
    var fromModule = PumpAsync(process.StandardOutput.BaseStream, channel, stop.Token);
    try {
      await Task.WhenAny(toModule, fromModule).ConfigureAwait(false);
      CloseQuietly(process.StandardInput);

      using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
      wait.CancelAfter(exitTimeout);
      try { await process.WaitForExitAsync(wait.Token).ConfigureAwait(false); }
      catch (OperationCanceledException) when (!ct.IsCancellationRequested) {
        throw new CodedException(ErrorCode.ModuleTimedOut);
      }

      // Let the last bytes the module wrote reach the client.
      await Task.WhenAny(fromModule, Task.Delay(_drainLimit, CancellationToken.None)).ConfigureAwait(false);
      if (process.ExitCode != 0) {
        throw new CodedException(ErrorCode.BrokerSessionFailed);
      }
    }
    finally {
      Kill(process);
      await stop.CancelAsync().ConfigureAwait(false);
      await ObserveAsync(toModule, fromModule, diagnostics).ConfigureAwait(false);
    }
  }

  private static async Task PumpAsync(Stream from, Stream to, CancellationToken ct) {
    var buffer = new byte[BUFFER_SIZE];
    int read;
    while ((read = await from.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0) {
      await to.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
      await to.FlushAsync(ct).ConfigureAwait(false);
    }
  }

  private static void CloseQuietly(StreamWriter input) {
    try { input.Close(); }
    catch (IOException) {
      /* The module already exited. */
    }
  }

  private static void Kill(Process process) {
    try {
      if (!process.HasExited) {
        process.Kill(true);
      }
    }
    catch (Exception error) when (error is InvalidOperationException or Win32Exception) {
      /* It exited meanwhile. */
    }
  }

  /// <summary>
  ///   Waits for the copies to end, but not for long: a process the module left behind can hold its stdout open, and
  ///   it must not keep one of the broker's sessions busy.
  /// </summary>
  private static async Task ObserveAsync(params Task[] tasks) {
    try { await Task.WhenAll(tasks).WaitAsync(_drainLimit).ConfigureAwait(false); }
    catch (Exception error) when (error is IOException or
                                    OperationCanceledException or
                                    ObjectDisposedException or
                                    TimeoutException) {
      /* The session already ended; its outcome was decided above. */
    }
  }
}
