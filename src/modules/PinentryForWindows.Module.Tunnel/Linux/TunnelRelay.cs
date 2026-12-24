// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using PinentryForWindows.Cli.Terminal;
using PinentryForWindows.Contracts.Errors;

namespace PinentryForWindows.Module.Tunnel.Linux;

/// <summary>Serves one Unix socket per target and opens a channel to the broker for every connection.</summary>
[SupportedOSPlatform("linux")]
internal static class TunnelRelay {
  private const int MAX_SESSIONS = 8;

  /// <summary>Runs until <paramref name="ct" /> or SIGTERM. If one socket cannot be opened, none is left behind.</summary>
  public static async Task RunAsync(IReadOnlyList<(TunnelTarget Target, string Path)> endpoints,
    Func<TunnelTarget, ProcessStartInfo> channel, Func<CancellationToken, Task> onListening, CancellationToken ct) {
    foreach (var (_, path) in endpoints) TunnelSockets.Validate(path);

    var listeners = new List<Listener>();
    using var shutdown = CancellationTokenSource.CreateLinkedTokenSource(ct);
    try {
      foreach (var (target, path) in endpoints) {
        listeners.Add(await OpenAsync(target, path, ct).ConfigureAwait(false));
        await Console.Error.WriteLineAsync($"Tunnel socket for {target.Name()} listening at {path}.")
          .ConfigureAwait(false);
      }

      await onListening(ct).ConfigureAwait(false);
      await RunWithSignalsAsync(listeners, channel, shutdown).ConfigureAwait(false);
    }
    finally {
      foreach (var listener in listeners) listener.Dispose();
    }
  }

  private static async Task<Listener> OpenAsync(TunnelTarget target, string path, CancellationToken ct) {
    var parent = Path.GetDirectoryName(path)!;
    Directory.CreateDirectory(parent);
    File.SetUnixFileMode(parent, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    await EnsureSocketPathAvailableAsync(path, ct).ConfigureAwait(false);

    var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
    try {
      socket.Bind(new UnixDomainSocketEndPoint(path));
      File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
      socket.Listen(MAX_SESSIONS);
      return new Listener(socket, path, target);
    }
    catch {
      socket.Dispose();
      throw;
    }
  }

  private static async Task RunWithSignalsAsync(List<Listener> listeners, Func<TunnelTarget, ProcessStartInfo> channel,
    CancellationTokenSource shutdown) {
    using var sighup = PosixSignalRegistration.Create(PosixSignal.SIGHUP, static context => context.Cancel = true);
    using var sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
    {
      context.Cancel = true;
      shutdown.Cancel();
    });

    var loops = listeners.Select(listener => AcceptLoopAsync(listener, channel, shutdown.Token)).ToArray();
    try { await Task.WhenAny(loops).ConfigureAwait(false); }
    finally {
      // One socket failing must not leave the other one serving on its own.
      await shutdown.CancelAsync().ConfigureAwait(false);
      await Task.WhenAll(loops).ConfigureAwait(false);
    }
  }

  private static async Task AcceptLoopAsync(Listener listener, Func<TunnelTarget, ProcessStartInfo> channel,
    CancellationToken ct) {
    using var permits = new SemaphoreSlim(MAX_SESSIONS);
    var active = new ConcurrentDictionary<long, Task>();
    long nextSession = 0;

    try {
      while (!ct.IsCancellationRequested) {
        await permits.WaitAsync(ct).ConfigureAwait(false);
        Socket client;
        try { client = await listener.Socket.AcceptAsync(ct).ConfigureAwait(false); }
        catch {
          permits.Release();
          throw;
        }

        var id = Interlocked.Increment(ref nextSession);
        var session = RunTrackedSessionAsync(id, client, listener.Target, channel, active, permits, ct);
        active[id] = session;
        if (session.IsCompleted) {
          // It may have ended before it was added, as startup checks do.
          active.TryRemove(id, out var _);
        }
      }
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    finally {
      using var grace = new CancellationTokenSource(TimeSpan.FromSeconds(10));
      try { await Task.WhenAll(active.Values).WaitAsync(grace.Token).ConfigureAwait(false); }
      catch (OperationCanceledException) { }
    }
  }

  private static async Task RunTrackedSessionAsync(long id, Socket client, TunnelTarget target,
    Func<TunnelTarget, ProcessStartInfo> channel, ConcurrentDictionary<long, Task> active, SemaphoreSlim permits,
    CancellationToken ct) {
    try { await HandleClientAsync(client, target, channel, ct).ConfigureAwait(false); }
    finally {
      active.TryRemove(id, out var _);
      permits.Release();
    }
  }

  private static async Task EnsureSocketPathAvailableAsync(string path, CancellationToken ct) {
    if (!File.Exists(path)) {
      return;
    }

    using var probe = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
    timeout.CancelAfter(TimeSpan.FromMilliseconds(200));
    try { await probe.ConnectAsync(new UnixDomainSocketEndPoint(path), timeout.Token).ConfigureAwait(false); }
    catch (Exception error) when
      (error is SocketException or OperationCanceledException && !ct.IsCancellationRequested) {
      // Nobody is listening: the file was left behind by a tunnel that was killed.
      File.Delete(path);
      return;
    }

    throw new CodedException(ErrorCode.SocketInUse);
  }

  private static async Task HandleClientAsync(Socket client, TunnelTarget target,
    Func<TunnelTarget, ProcessStartInfo> channel, CancellationToken ct) {
    using (client) {
      // Startup checks connect and leave without sending anything; they need no broker session.
      if (client.Poll(0, SelectMode.SelectRead) &&
          client.Available == 0) {
        return;
      }

      try { await ChannelSession.RunAsync(client, target, channel(target), ct).ConfigureAwait(false); }
      catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
      catch (Exception error) { ErrorReporter.Report(error, false); }
    }
  }

  /// <summary>Disposing it removes the socket file.</summary>
  private sealed class Listener(Socket socket, string path, TunnelTarget target) : IDisposable {
    public Socket Socket => socket;
    public TunnelTarget Target => target;

    public void Dispose() {
      try { File.Delete(path); }
      catch (IOException) { }

      socket.Dispose();
    }
  }
}
