// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using PinentryForWindows.Contracts.Errors;

namespace PinentryForWindows.Linux.Relay;

/// <summary>
///   Broker side of a session. An accepted session always brings something from the broker: the greeting of the Assuan
///   protocols or the answer to the first SSH request. A connection that ends before the first byte was refused; TLS
///   1.3 reports a rejected client certificate only here, after the handshake.
/// </summary>
internal sealed class BrokerSessionStream(Stream inner) : Stream {
  private volatile bool _receivedAny;

  public override bool CanRead => inner.CanRead;
  public override bool CanSeek => false;
  public override bool CanWrite => inner.CanWrite;
  public override long Length => throw new NotSupportedException();
  public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

  public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) {
    int count;
    try { count = await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false); }
    catch (Exception error) when (IsTransportFailure(error)) { throw Closed(error); }

    if (count > 0) {
      _receivedAny = true;
    }
    else if (!_receivedAny &&
             !buffer.IsEmpty) {
      throw Closed(null);
    }

    return count;
  }

  public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer,
    CancellationToken cancellationToken = default) {
    try { await inner.WriteAsync(buffer, cancellationToken).ConfigureAwait(false); }
    catch (Exception error) when (IsTransportFailure(error)) { throw Closed(error); }
  }

  public override async Task FlushAsync(CancellationToken cancellationToken) {
    try { await inner.FlushAsync(cancellationToken).ConfigureAwait(false); }
    catch (Exception error) when (IsTransportFailure(error)) { throw Closed(error); }
  }

  /// <summary>
  ///   Tells the broker that the local client left, so it can drop a signature nobody is waiting for. Answers can
  ///   still be read.
  /// </summary>
  public async Task FinishSendingAsync() {
    try {
      switch (inner) {
        case SslStream tls: await tls.ShutdownAsync().ConfigureAwait(false); break;
        case NetworkStream network: network.Socket.Shutdown(SocketShutdown.Send); break;
      }
    }
    catch (Exception error) when (IsTransportFailure(error) || error is InvalidOperationException) {
      // The broker closed first; the pending read reports why.
    }
  }

  public override void Flush()
    => inner.Flush();

  public override int Read(byte[] buffer, int offset, int count)
    => throw new NotSupportedException();

  public override void Write(byte[] buffer, int offset, int count)
    => throw new NotSupportedException();

  public override long Seek(long offset, SeekOrigin origin)
    => throw new NotSupportedException();

  public override void SetLength(long value)
    => throw new NotSupportedException();

  protected override void Dispose(bool disposing) {
    if (disposing) {
      inner.Dispose();
    }

    base.Dispose(disposing);
  }

  public override async ValueTask DisposeAsync() {
    await inner.DisposeAsync().ConfigureAwait(false);
    await base.DisposeAsync().ConfigureAwait(false);
  }

  private static bool IsTransportFailure(Exception error)
    => error is IOException or SocketException or AuthenticationException;

  private CodedException Closed(Exception? error)
    => new(_receivedAny ? ErrorCode.ConnectionLost : ErrorCode.BrokerClosedConnection, null, error);
}
