// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Net.Sockets;
using System.Security.Authentication;
using PinentryForWindows.Contracts.Errors;

namespace PinentryForWindows.Linux.Relay;

/// <summary>
///   Broker side of a session. An accepted session always starts with a byte from the broker, the first of the Assuan
///   greeting. A connection that ends before the first byte was refused; TLS 1.3 reports a rejected client certificate
///   only here, after the handshake.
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
