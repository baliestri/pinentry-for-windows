// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Net.Sockets;

namespace PinentryForWindows.Linux.Relay;

/// <summary>Keeps the imported AF_VSOCK socket alive for as long as the TLS stream that uses it.</summary>
internal sealed class OwnedTransportStream(Stream inner, Socket socket) : Stream {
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
