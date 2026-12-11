// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Authentication;
using System.Security.Cryptography;
using PinentryForWindows.Relay.Diagnostics;
using PinentryForWindows.Relay.Security;
using PinentryForWindows.Relay.Transport;

namespace PinentryForWindows.Relay.Relay;

[SupportedOSPlatform("linux")]
internal static class AgentSocketRelay {
  private const int PORT = 44986;
  private const int MAX_SESSIONS = 8;
  private const int BUFFER_SIZE = 4096;
  private readonly static TimeSpan ConnectionBudget = TimeSpan.FromSeconds(15);

  public static async Task RunAsync(RelayIdentity identity, string socketPath, CancellationToken ct,
    Func<CancellationToken, Task<Stream>>? connectBrokerAsync = null) {
    if (!OperatingSystem.IsLinux()) {
      throw new PlatformNotSupportedException("Agent socket relay requires Linux under WSL2.");
    }

    var fullSocketPath = Path.GetFullPath(socketPath);
    ValidateSocketPath(fullSocketPath);

    identity.EnsureCurrent();
    using (identity.LoadClientCertificate()) { }

    VerboseLog.Write(VerboseEvent.IdentityLoaded);

    var parentDirectory = Path.GetDirectoryName(fullSocketPath) ??
                          throw new ArgumentException("Invalid Unix socket path.", nameof(socketPath));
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
        !fullSocketPath.StartsWith('/')) {
      throw new ArgumentException("Unix socket path must be an absolute Linux path.", nameof(fullSocketPath));
    }

    if (string.Equals(fullSocketPath, "/mnt", StringComparison.Ordinal) ||
        fullSocketPath.StartsWith("/mnt/", StringComparison.Ordinal)) {
      throw new UnauthorizedAccessException(
        "Agent Unix socket must reside on the Linux filesystem, not under /mnt/.");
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
        catch (Exception error) when (error is OperationCanceledException or TimeoutException or IOException
                                        or SocketException or ObjectDisposedException) { }
      }
    }
    finally {
      await linked.CancelAsync().ConfigureAwait(false);
      try {
        await Task.WhenAll(localToRemote, remoteToLocal)
          .WaitAsync(TimeSpan.FromSeconds(1), CancellationToken.None).ConfigureAwait(false);
      }
      catch (Exception error) when (error is OperationCanceledException or TimeoutException or IOException
                                      or SocketException or ObjectDisposedException) { }
    }
  }

  private static async Task EnsureSocketPathAvailableAsync(string fullSocketPath, CancellationToken ct) {
    if (!File.Exists(fullSocketPath)) {
      return;
    }

    using var probe = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
    timeout.CancelAfter(TimeSpan.FromMilliseconds(200));
    try {
      await probe.ConnectAsync(new UnixDomainSocketEndPoint(fullSocketPath), timeout.Token).ConfigureAwait(false);
      throw new InvalidOperationException("Another process is already listening on the requested agent socket.");
    }
    catch (Exception error) when
      (error is SocketException or OperationCanceledException && !ct.IsCancellationRequested) {
      File.Delete(fullSocketPath);
    }
  }

  private static async Task HandleClientAsync(Socket client, RelayIdentity identity,
    Func<CancellationToken, Task<Stream>>? connectBrokerAsync, CancellationToken ct) {
    using (client) {
      var local = new NetworkStream(client, false);
      await using var localScope = local.ConfigureAwait(false);

      try {
        var broker = connectBrokerAsync is not null
          ? await connectBrokerAsync(ct).ConfigureAwait(false)
          : await ConnectBrokerViaVsockAsync(identity, ct).ConfigureAwait(false);
        await using var brokerScope = broker.ConfigureAwait(false);
        await PumpRawAsync(local, broker, ct).ConfigureAwait(false);
        VerboseLog.Write(VerboseEvent.AgentSessionFinished);
      }
      catch (Exception error) when (error is AuthenticationException or IOException or SocketException or
                                      OperationCanceledException or TimeoutException or IdentityExpiredException) {
        await Console.Error.WriteLineAsync($"Relay agent connection closed: {error.GetType().Name}.")
          .ConfigureAwait(false);
      }
    }
  }

  private static async Task<Stream> ConnectBrokerViaVsockAsync(RelayIdentity identity, CancellationToken ct) {
    identity.EnsureCurrent();
    using var clientCertificate = identity.LoadClientCertificate();

    var elapsed = Stopwatch.StartNew();
    Socket? socket = null;
    VerboseLog.Write(VerboseEvent.VsockConnecting);
    while (socket is null &&
           elapsed.Elapsed < ConnectionBudget) {
      ct.ThrowIfCancellationRequested();
      try {
        var remaining = ConnectionBudget - elapsed.Elapsed;
        socket = VsockConnector.Connect(PORT,
          remaining < TimeSpan.FromSeconds(2) ? remaining : TimeSpan.FromSeconds(2), ct);
      }
      catch (Exception error) when
        (error is SocketException or TimeoutException && elapsed.Elapsed < ConnectionBudget) {
        await Task.Delay(TimeSpan.FromMilliseconds(200), ct).ConfigureAwait(false);
      }
    }

    if (socket is null) {
      throw new TimeoutException("Broker was not available within the connection budget.");
    }

    VerboseLog.Write(VerboseEvent.VsockConnected);
    var network = new VsockStream(socket);
    try {
      using var handshake = CancellationTokenSource.CreateLinkedTokenSource(ct);
      handshake.CancelAfter(TimeSpan.FromSeconds(10));
      var secure = await RelayTls.AuthenticateAsync(network, identity, clientCertificate, handshake.Token,
        RelayTls.GpgAgentExtraProtocol).ConfigureAwait(false);
      VerboseLog.Write(VerboseEvent.TlsAuthenticated);
      return new OwnedTransportStream(secure, socket);
    }
    catch {
      await network.DisposeAsync().ConfigureAwait(false);
      socket.Dispose();
      throw;
    }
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

  private sealed class OwnedTransportStream(Stream inner, Socket socket) : Stream {
    public override bool CanRead => inner.CanRead;
    public override bool CanSeek => false;
    public override bool CanWrite => inner.CanWrite;
    public override long Length => throw new NotSupportedException();

    public override long Position {
      get => throw new NotSupportedException();
      set => throw new NotSupportedException();
    }

    public override void Flush()
      => inner.Flush();

    public override Task FlushAsync(CancellationToken cancellationToken)
      => inner.FlushAsync(cancellationToken);

    public override int Read(byte[] buffer, int offset, int count)
      => inner.Read(buffer, offset, count);

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
      => inner.ReadAsync(buffer, cancellationToken);

    public override long Seek(long offset, SeekOrigin origin)
      => throw new NotSupportedException();

    public override void SetLength(long value)
      => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count)
      => inner.Write(buffer, offset, count);

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
      => inner.WriteAsync(buffer, cancellationToken);

    protected override void Dispose(bool disposing) {
      if (disposing) {
        inner.Dispose();
        socket.Dispose();
      }

      base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync() {
      await inner.DisposeAsync().ConfigureAwait(false);
      socket.Dispose();
      await base.DisposeAsync().ConfigureAwait(false);
    }
  }
}
