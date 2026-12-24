// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Buffers.Binary;

namespace PinentryForWindows.Module.Tunnel.Windows;

/// <summary>Framing of the SSH agent protocol: a 32-bit big-endian length followed by the message body.</summary>
internal static class SshAgentMessage {
  public const int HEADER_LENGTH = 4;
  private const int MAX_BODY_BYTES = 256 * 1024;
  private const byte SUCCESS = 6;

  public static ReadOnlyMemory<byte> Failure { get; } = new byte[] { 0, 0, 0, 1, 5 };

  public static bool IsSuccess(ReadOnlySpan<byte> message)
    => message.Length == HEADER_LENGTH + 1 && message[HEADER_LENGTH] == SUCCESS;

  public static async Task WriteAsync(Stream destination, ReadOnlyMemory<byte> message, CancellationToken ct) {
    await destination.WriteAsync(message, ct).ConfigureAwait(false);
    await destination.FlushAsync(ct).ConfigureAwait(false);
  }

  /// <summary>Reads one message with its length prefix, or <see langword="null" /> at a clean end of stream.</summary>
  public static async Task<byte[]?> ReadAsync(Stream source, CancellationToken ct) {
    var header = new byte[HEADER_LENGTH];
    var count = await source.ReadAtLeastAsync(header, HEADER_LENGTH, false, ct).ConfigureAwait(false);
    if (count == 0) {
      return null;
    }

    if (count < HEADER_LENGTH) {
      throw new EndOfStreamException();
    }

    var length = BinaryPrimitives.ReadUInt32BigEndian(header);
    if (length is 0 or > MAX_BODY_BYTES) {
      throw new InvalidDataException("The SSH agent message has an invalid length.");
    }

    var message = new byte[HEADER_LENGTH + (int)length];
    header.CopyTo(message, 0);
    await source.ReadExactlyAsync(message.AsMemory(HEADER_LENGTH), ct).ConfigureAwait(false);
    return message;
  }
}
