// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using PinentryForWindows.Errors;
using PinentryForWindows.Relay.Diagnostics;
using PinentryForWindows.Relay.Security;

namespace PinentryForWindows.Relay.Relay;

[SupportedOSPlatform("linux")]
internal static class AgentSocketRelay {
  private const int MAX_SESSIONS = 8;
  private const int BUFFER_SIZE = 4096;

  public static async Task RunAsync(RelayIdentity identity, string socketPath, CancellationToken ct,
    Func<CancellationToken, Task<Stream>>? connectBrokerAsync = null) {
    if (!OperatingSystem.IsLinux()) {
      throw new PfwException(PfwErrorCode.UnsupportedPlatform);
    }

    var fullSocketPath = Path.GetFullPath(socketPath);
    ValidateSocketPath(fullSocketPath);

    identity.EnsureCurrent();
    using (identity.LoadClientCertificate()) { }

    VerboseLog.Write(VerboseEvent.IdentityLoaded);

    var parentDirectory = Path.GetDirectoryName(fullSocketPath) ??
                          throw new PfwException(PfwErrorCode.SocketPathInvalid);
    Directory.CreateDirectory(parentDirectory);
    File.SetUnixFileMode(parentDirectory,
      UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

    await EnsureSocketPathAvailableAsync(fullSocketPath, ct).ConfigureAwait(false);

    using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
    listener.Bind(new UnixDomainSocketEndPoint(fullSocketPath));
    File.SetUnixFileMode(fullSocketPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    listener.Listen(MAX_SESSIONS);

    VerboseLog.Write(VerboseEvent.AgentSocketListening);
    await Console.Error.WriteLineAsync($"Relay agent socket listening at {fullSocketPath}.").ConfigureAwait(false);

    using var shutdown = CancellationTokenSource.CreateLinkedTokenSource(ct);
    try {
      await RunWithSignalsAsync(listener, identity, connectBrokerAsync, shutdown).ConfigureAwait(false);
    }
    finally {
      try {
        if (File.Exists(fullSocketPath)) {
          File.Delete(fullSocketPath);
        }
      }
      catch (IOException) { }
    }
  }

  private static async Task RunWithSignalsAsync(Socket listener, RelayIdentity identity,
    Func<CancellationToken, Task<Stream>>? connectBrokerAsync, CancellationTokenSource shutdown) {
    using var sighup = PosixSignalRegistration.Create(PosixSignal.SIGHUP, static context => context.Cancel = true);
    using var sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
    {
      context.Cancel = true;
      shutdown.Cancel();
    });
    await AcceptLoopAsync(listener, identity, connectBrokerAsync, shutdown.Token).ConfigureAwait(false);
  }

  private static async Task AcceptLoopAsync(Socket listener, RelayIdentity identity,
    Func<CancellationToken, Task<Stream>>? connectBrokerAsync, CancellationToken ct) {
    using var permits = new SemaphoreSlim(MAX_SESSIONS);
    var active = new ConcurrentDictionary<long, Task>();
    long nextSession = 0;

    try {
      while (!ct.IsCancellationRequested) {
        await permits.WaitAsync(ct).ConfigureAwait(false);
        Socket client;
        try { client = await listener.AcceptAsync(ct).ConfigureAwait(false); }
        catch {
          permits.Release();
          throw;
        }

        VerboseLog.Write(VerboseEvent.AgentClientAccepted);
        var id = Interlocked.Increment(ref nextSession);
        var session = RunTrackedSessionAsync(id, client, identity, connectBrokerAsync, active, permits, ct);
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

  private static async Task RunTrackedSessionAsync(long id, Socket client, RelayIdentity identity,
    Func<CancellationToken, Task<Stream>>? connectBrokerAsync, ConcurrentDictionary<long, Task> active,
    SemaphoreSlim permits, CancellationToken ct) {
    try {
      await HandleClientAsync(client, identity, connectBrokerAsync, ct).ConfigureAwait(false);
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
      throw new PfwException(PfwErrorCode.SocketPathInvalid);
    }
  }

  private static async Task PumpRawAsync(Stream local, Stream remote, CancellationToken ct) {
    using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
    var localToRemote = CopyStreamAsync(local, remote, linked.Token);
    var remoteToLocal = CopyStreamAsync(remote, local, linked.Token);

    try {
      var first = await Task.WhenAny(localToRemote, remoteToLocal).ConfigureAwait(false);
      await first.ConfigureAwait(false);

      if (first == localToRemote) {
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
      or ObjectDisposedException or PfwException;

  private static async Task EnsureSocketPathAvailableAsync(string fullSocketPath, CancellationToken ct) {
    if (!File.Exists(fullSocketPath)) {
      return;
    }

    using var probe = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
    timeout.CancelAfter(TimeSpan.FromMilliseconds(200));
    try {
      await probe.ConnectAsync(new UnixDomainSocketEndPoint(fullSocketPath), timeout.Token).ConfigureAwait(false);
      throw new PfwException(PfwErrorCode.SocketInUse);
    }
    catch (Exception error) when
      (error is SocketException or OperationCanceledException && !ct.IsCancellationRequested) {
      File.Delete(fullSocketPath);
    }
  }

  private static async Task HandleClientAsync(Socket client, RelayIdentity identity,
    Func<CancellationToken, Task<Stream>>? connectBrokerAsync, CancellationToken ct) {
    using (client) {
      // Startup checks connect and leave without sending anything; they need no broker session.
      if (client.Poll(0, SelectMode.SelectRead) &&
          client.Available == 0) {
        return;
      }

      try {
        var broker = connectBrokerAsync is not null
          ? await connectBrokerAsync(ct).ConfigureAwait(false)
          : await ConnectBrokerViaVsockAsync(identity, ct).ConfigureAwait(false);
        var session = new BrokerSessionStream(broker);
        await using var sessionScope = session.ConfigureAwait(false);
        await RunSessionAsync(client, session, ct).ConfigureAwait(false);
      }
      catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
      catch (Exception error) { PfwErrorReporter.Report(error, false); }
    }
  }

  private static async Task RunSessionAsync(Socket client, BrokerSessionStream broker, CancellationToken ct) {
    var local = new NetworkStream(client, false);
    await using var localScope = local.ConfigureAwait(false);
    try { await PumpRawAsync(local, broker, ct).ConfigureAwait(false); }
    catch (Exception error) when (error is IOException or SocketException or ObjectDisposedException) {
      // Broker failures arrive coded, so only the local client can have left here.
    }

    VerboseLog.Write(VerboseEvent.AgentSessionFinished);
  }

  private static async Task<Stream> ConnectBrokerViaVsockAsync(RelayIdentity identity, CancellationToken ct) {
    identity.EnsureReadyToConnect();
    using var clientCertificate = identity.LoadClientCertificate();
    return await BrokerConnector.ConnectAsync(identity, clientCertificate, ct, RelayTls.GpgAgentExtraProtocol)
      .ConfigureAwait(false);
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
}
