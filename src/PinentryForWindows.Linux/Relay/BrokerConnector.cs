// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.Cryptography.X509Certificates;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Linux.Diagnostics;
using PinentryForWindows.Linux.Security;
using PinentryForWindows.Linux.Transport;

namespace PinentryForWindows.Linux.Relay;

/// <summary>Opens the authenticated connection to the broker, shared by the pinentry and gpg-agent relays.</summary>
[SupportedOSPlatform("linux")]
internal static class BrokerConnector {
  private const int PORT = 44986;
  private readonly static TimeSpan _connectionBudget = TimeSpan.FromSeconds(15);
  private readonly static TimeSpan _attemptTimeout = TimeSpan.FromSeconds(2);
  private readonly static TimeSpan _handshakeTimeout = TimeSpan.FromSeconds(10);

  public static async Task<Stream> ConnectAsync(RelayIdentity identity, X509Certificate2 clientCertificate,
    CancellationToken ct, SslApplicationProtocol? applicationProtocol = null) {
    VerboseLog.Write(VerboseEvent.VsockConnecting);
    var socket = await ConnectSocketAsync(ct).ConfigureAwait(false);
    VerboseLog.Write(VerboseEvent.VsockConnected);

    var network = new VsockStream(socket);
    using var handshake = CancellationTokenSource.CreateLinkedTokenSource(ct);
    handshake.CancelAfter(_handshakeTimeout);
    try {
      var secure = await RelayTls.AuthenticateAsync(network, identity, clientCertificate, handshake.Token,
        applicationProtocol).ConfigureAwait(false);
      VerboseLog.Write(VerboseEvent.TlsAuthenticated);
      return new OwnedTransportStream(secure, socket);
    }
    catch (Exception error) {
      await network.DisposeAsync().ConfigureAwait(false);
      socket.Dispose();
      if (error is OperationCanceledException &&
          !ct.IsCancellationRequested) {
        throw new CodedException(ErrorCode.TlsHandshakeFailed, "the broker did not finish the TLS handshake in time",
          error);
      }

      throw;
    }
  }

  private static async Task<Socket> ConnectSocketAsync(CancellationToken ct) {
    var elapsed = Stopwatch.StartNew();
    Exception? lastError = null;
    while (true) {
      ct.ThrowIfCancellationRequested();
      var remaining = _connectionBudget - elapsed.Elapsed;
      if (remaining <= TimeSpan.Zero) {
        throw new CodedException(ErrorCode.BrokerUnreachable, null, lastError);
      }

      try { return VsockConnector.Connect(PORT, remaining < _attemptTimeout ? remaining : _attemptTimeout, ct); }
      catch (Exception error) when (error is SocketException or TimeoutException) { lastError = error; }

      await Task.Delay(TimeSpan.FromMilliseconds(200), ct).ConfigureAwait(false);
    }
  }
}
