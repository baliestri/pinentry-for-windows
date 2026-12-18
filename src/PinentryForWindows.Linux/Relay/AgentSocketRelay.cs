// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Collections.Concurrent;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using PinentryForWindows.Cli.Terminal;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Linux.Diagnostics;
using PinentryForWindows.Linux.Security;

namespace PinentryForWindows.Linux.Relay;

[SupportedOSPlatform("linux")]
internal static class AgentSocketRelay {
  private const int MAX_SESSIONS = 8;
  private const int BUFFER_SIZE = 4096;

  /// <summary>
  ///   Serves the gpg-agent socket and, when <paramref name="sshSocketPath" /> is given, the SSH agent socket. If one
  ///   of them cannot be opened, neither is left behind.
  /// </summary>
  public static async Task RunAsync(RelayIdentity identity, string socketPath, string? sshSocketPath,
    CancellationToken ct, Func<SslApplicationProtocol, CancellationToken, Task<Stream>>? connectBrokerAsync = null,
    Func<CancellationToken, Task>? onListening = null) {
    if (!OperatingSystem.IsLinux()) {
      throw new CodedException(ErrorCode.UnsupportedPlatform);
    }

    var endpoints = new List<(string Path, SslApplicationProtocol Protocol)> {
      (Path.GetFullPath(socketPath), RelayTls.GpgAgentExtraProtocol)
    };
    if (sshSocketPath is not null) {
      endpoints.Add((Path.GetFullPath(sshSocketPath), RelayTls.SshAgentProtocol));
    }

    foreach (var (path, _) in endpoints) ValidateSocketPath(path);

    identity.EnsureCurrent();
    using (identity.LoadClientCertificate()) { }

    VerboseLog.Write(VerboseEvent.IdentityLoaded);

    var connect = connectBrokerAsync ?? ((protocol, token) => ConnectBrokerViaVsockAsync(identity, protocol, token));
    var sockets = new List<AgentSocket>();
    using var shutdown = CancellationTokenSource.CreateLinkedTokenSource(ct);
    try {
      foreach (var (path, protocol) in endpoints) {
        sockets.Add(await OpenAsync(path, protocol, connect, ct).ConfigureAwait(false));
        VerboseLog.Write(VerboseEvent.AgentSocketListening);
        await Console.Error.WriteLineAsync($"Relay agent socket listening at {path}.").ConfigureAwait(false);
      }

      if (onListening is not null) {
        await onListening(ct).ConfigureAwait(false);
      }

      await RunWithSignalsAsync(sockets, shutdown).ConfigureAwait(false);
    }
    finally {
      foreach (var socket in sockets) socket.Dispose();
    }
  }

  private static async Task<AgentSocket> OpenAsync(string path, SslApplicationProtocol protocol,
    Func<SslApplicationProtocol, CancellationToken, Task<Stream>> connect, CancellationToken ct) {
    var parentDirectory = Path.GetDirectoryName(path) ?? throw new CodedException(ErrorCode.SocketPathInvalid);
    Directory.CreateDirectory(parentDirectory);
    File.SetUnixFileMode(parentDirectory,
      UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

    await EnsureSocketPathAvailableAsync(path, ct).ConfigureAwait(false);

    var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
    try {
      listener.Bind(new UnixDomainSocketEndPoint(path));
      File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
      listener.Listen(MAX_SESSIONS);
      return new AgentSocket(listener, path, protocol, connect);
    }
    catch {
      listener.Dispose();
      throw;
    }
  }

  private static async Task RunWithSignalsAsync(List<AgentSocket> sockets, CancellationTokenSource shutdown) {
    using var sighup = PosixSignalRegistration.Create(PosixSignal.SIGHUP, static context => context.Cancel = true);
    using var sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
    {
      context.Cancel = true;
      shutdown.Cancel();
    });

    var loops = sockets.Select(socket => AcceptLoopAsync(socket, shutdown.Token)).ToArray();
    try { await Task.WhenAny(loops).ConfigureAwait(false); }
    finally {
      // One socket failing must not leave the other one serving on its own.
      await shutdown.CancelAsync().ConfigureAwait(false);
      await Task.WhenAll(loops).ConfigureAwait(false);
    }
  }

  private static async Task AcceptLoopAsync(AgentSocket socket, CancellationToken ct) {
    using var permits = new SemaphoreSlim(MAX_SESSIONS);
    var active = new ConcurrentDictionary<long, Task>();
    long nextSession = 0;

    try {
      while (!ct.IsCancellationRequested) {
        await permits.WaitAsync(ct).ConfigureAwait(false);
        Socket client;
        try { client = await socket.Listener.AcceptAsync(ct).ConfigureAwait(false); }
        catch {
          permits.Release();
          throw;
        }

        VerboseLog.Write(VerboseEvent.AgentClientAccepted);
        var id = Interlocked.Increment(ref nextSession);
        var session = RunTrackedSessionAsync(id, client, socket, active, permits, ct);
        active[id] = session;
      }
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    finally {
      using var grace = new CancellationTokenSource(TimeSpan.FromSeconds(10));
      try { await Task.WhenAll(active.Values).WaitAsync(grace.Token).ConfigureAwait(false); }
      catch (OperationCanceledException) { }
    }
  }

  private static async Task RunTrackedSessionAsync(long id, Socket client, AgentSocket socket,
    ConcurrentDictionary<long, Task> active, SemaphoreSlim permits, CancellationToken ct) {
    try {
      await HandleClientAsync(client, socket, ct).ConfigureAwait(false);
    }
    finally {
      active.TryRemove(id, out var _);
      permits.Release();
    }
  }

  internal static void ValidateSocketPath(string fullSocketPath) {
    if (string.IsNullOrWhiteSpace(fullSocketPath) ||
        !fullSocketPath.StartsWith('/') ||
        string.Equals(fullSocketPath, "/mnt", StringComparison.Ordinal) ||
        fullSocketPath.StartsWith("/mnt/", StringComparison.Ordinal)) {
      throw new CodedException(ErrorCode.SocketPathInvalid);
    }
  }

  private static async Task PumpRawAsync(Stream local, BrokerSessionStream remote, bool announceEnd,
    CancellationToken ct) {
    using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
    var localToRemote = CopyStreamAsync(local, remote, linked.Token);
    var remoteToLocal = CopyStreamAsync(remote, local, linked.Token);

    try {
      var first = await Task.WhenAny(localToRemote, remoteToLocal).ConfigureAwait(false);
      await first.ConfigureAwait(false);

      if (first == localToRemote) {
        if (announceEnd) {
          await remote.FinishSendingAsync().ConfigureAwait(false);
        }

        try { await remoteToLocal.WaitAsync(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false); }
        catch (Exception error) when (IsTeardownError(error)) { }
      }
    }
    finally {
      await linked.CancelAsync().ConfigureAwait(false);
      try {
        await Task.WhenAll(localToRemote, remoteToLocal)
          .WaitAsync(TimeSpan.FromSeconds(1), CancellationToken.None).ConfigureAwait(false);
      }
      catch (Exception error) when (IsTeardownError(error)) { }
    }
  }

  private static bool IsTeardownError(Exception error)
    => error is OperationCanceledException or TimeoutException or IOException or SocketException
      or ObjectDisposedException or CodedException;

  private static async Task EnsureSocketPathAvailableAsync(string fullSocketPath, CancellationToken ct) {
    if (!File.Exists(fullSocketPath)) {
      return;
    }

    using var probe = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
    timeout.CancelAfter(TimeSpan.FromMilliseconds(200));
    try {
      await probe.ConnectAsync(new UnixDomainSocketEndPoint(fullSocketPath), timeout.Token).ConfigureAwait(false);
      throw new CodedException(ErrorCode.SocketInUse);
    }
    catch (Exception error) when
      (error is SocketException or OperationCanceledException && !ct.IsCancellationRequested) {
      File.Delete(fullSocketPath);
    }
  }

  private static async Task HandleClientAsync(Socket client, AgentSocket socket, CancellationToken ct) {
    using (client) {
      // Startup checks connect and leave without sending anything; they need no broker session.
      if (client.Poll(0, SelectMode.SelectRead) &&
          client.Available == 0) {
        return;
      }

      try {
        var broker = await socket.ConnectBrokerAsync(socket.Protocol, ct).ConfigureAwait(false);
        var session = new BrokerSessionStream(broker);
        await using var sessionScope = session.ConfigureAwait(false);
        await RunSessionAsync(client, session, socket.Protocol == RelayTls.SshAgentProtocol, ct).ConfigureAwait(false);
      }
      catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
      catch (Exception error) { ErrorReporter.Report(error, false); }
    }
  }

  private static async Task RunSessionAsync(Socket client, BrokerSessionStream broker, bool announceEnd,
    CancellationToken ct) {
    var local = new NetworkStream(client, false);
    await using var localScope = local.ConfigureAwait(false);
    try { await PumpRawAsync(local, broker, announceEnd, ct).ConfigureAwait(false); }
    catch (Exception error) when (error is IOException or SocketException or ObjectDisposedException) {
      // Broker failures arrive coded, so only the local client can have left here.
    }

    VerboseLog.Write(VerboseEvent.AgentSessionFinished);
  }

  private static async Task<Stream> ConnectBrokerViaVsockAsync(RelayIdentity identity,
    SslApplicationProtocol protocol, CancellationToken ct) {
    identity.EnsureReadyToConnect();
    using var clientCertificate = identity.LoadClientCertificate();
    return await BrokerConnector.ConnectAsync(identity, clientCertificate, ct, protocol).ConfigureAwait(false);
  }

  private static async Task CopyStreamAsync(Stream source, Stream destination, CancellationToken ct) {
    var buffer = new byte[BUFFER_SIZE];
    try {
      while (true) {
        var count = await source.ReadAsync(buffer, ct).ConfigureAwait(false);
        if (count == 0) {
          break;
        }

        await destination.WriteAsync(buffer.AsMemory(0, count), ct).ConfigureAwait(false);
        await destination.FlushAsync(ct).ConfigureAwait(false);
      }
    }
    finally { CryptographicOperations.ZeroMemory(buffer); }
  }

  /// <summary>A listening Unix socket and the broker protocol behind it. Disposing it removes the socket file.</summary>
  private sealed class AgentSocket(
    Socket listener,
    string path,
    SslApplicationProtocol protocol,
    Func<SslApplicationProtocol, CancellationToken, Task<Stream>> connectBrokerAsync
  ) : IDisposable {
    public Socket Listener => listener;
    public SslApplicationProtocol Protocol => protocol;
    public Func<SslApplicationProtocol, CancellationToken, Task<Stream>> ConnectBrokerAsync => connectBrokerAsync;

    public void Dispose() {
      try {
        if (File.Exists(path)) {
          File.Delete(path);
        }
      }
      catch (IOException) { }

      listener.Dispose();
    }
  }
}
