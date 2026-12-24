// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Buffers.Binary;
using System.Net.Sockets;
using PinentryForWindows.Contracts.Errors;

namespace PinentryForWindows.Module.Tunnel.Windows;

/// <summary>
///   Forwards SSH agent messages one request at a time, letting through only the ones that list keys or sign.
///   Every other request is answered with a failure here and never reaches the Windows agent.
/// </summary>
internal static class SshAgentBridge {
  private const int MAX_SESSION_BINDS = 16;
  private const byte REQUEST_IDENTITIES = 11;
  private const byte SIGN_REQUEST = 13;
  private const byte EXTENSION = 27;

  /// <param name="input">What the authenticated WSL client sends.</param>
  /// <param name="output">Where the answers go.</param>
  /// <param name="exchangeAsync">
  ///   Sends messages over one agent connection and returns the answer to the last one. Cancellation only applies
  ///   until the agent receives them.
  /// </param>
  /// <param name="ct">Ends the session.</param>
  public static async Task RunAsync(Stream input, Stream output,
    Func<IReadOnlyList<byte[]>, CancellationToken, Task<byte[]>> exchangeAsync, CancellationToken ct) {
    using var session = CancellationTokenSource.CreateLinkedTokenSource(ct);
    // Each request uses its own agent connection, so the bindings the agent accepted are repeated on every one.
    var binds = new List<byte[]>();
    var nextRequest = SshAgentMessage.ReadAsync(input, session.Token);
    var exchange = Task.FromResult(Array.Empty<byte>());
    try {
      while (await nextRequest.ConfigureAwait(false) is { } request) {
        var isBind = request[SshAgentMessage.HEADER_LENGTH] == EXTENSION;
        if (!IsAllowed(request.AsSpan(SshAgentMessage.HEADER_LENGTH)) ||
            isBind && binds.Count >= MAX_SESSION_BINDS) {
          await SshAgentMessage.WriteAsync(output, SshAgentMessage.Failure, ct).ConfigureAwait(false);
          nextRequest = SshAgentMessage.ReadAsync(input, session.Token);
          continue;
        }

        exchange = exchangeAsync([.. binds, request], session.Token);
        nextRequest = SshAgentMessage.ReadAsync(input, session.Token);
        if (await PeerLeftFirstAsync(nextRequest, exchange).ConfigureAwait(false)) {
          return;
        }

        var answer = await exchange.ConfigureAwait(false);
        if (isBind && SshAgentMessage.IsSuccess(answer)) {
          binds.Add(request);
        }

        await SshAgentMessage.WriteAsync(output, answer, ct).ConfigureAwait(false);
      }
    }
    finally {
      await session.CancelAsync().ConfigureAwait(false);
      await FinishExchangeAsync(exchange).ConfigureAwait(false);
      await IgnoreTeardownAsync(nextRequest).ConfigureAwait(false);
    }
  }

  /// <summary>Checks a message body, without its length prefix, against the list of forwarded requests.</summary>
  internal static bool IsAllowed(ReadOnlySpan<byte> body) {
    if (body.IsEmpty) {
      return false;
    }

    return body[0] switch {
      REQUEST_IDENTITIES or SIGN_REQUEST => true,
      EXTENSION => IsSessionBind(body[1..]),
      var _ => false
    };
  }

  // Binds a connection to the SSH host it serves; it only narrows what the agent may sign.
  private static bool IsSessionBind(ReadOnlySpan<byte> contents) {
    const int LENGTH_PREFIX = 4;
    var name = "session-bind@openssh.com"u8;
    return contents.Length >= LENGTH_PREFIX + name.Length &&
           BinaryPrimitives.ReadUInt32BigEndian(contents) == (uint)name.Length &&
           contents.Slice(LENGTH_PREFIX, name.Length).SequenceEqual(name);
  }

  // A signature can wait on a PIN or a touch, so the peer is watched meanwhile. A request that arrives early is kept.
  private static async Task<bool> PeerLeftFirstAsync(Task<byte[]?> nextRequest, Task exchange) {
    if (await Task.WhenAny(nextRequest, exchange).ConfigureAwait(false) == exchange) {
      return false;
    }

    return await nextRequest.ConfigureAwait(false) is null;
  }

  // This process serves one session, so leaving now would abandon a request the agent already has. Nobody is left to
  // be told how it ends, and the broker stops the module if it takes too long.
  private static async Task FinishExchangeAsync(Task exchange) {
    try { await exchange.ConfigureAwait(false); }
    catch (Exception error) when (IsTeardown(error)) { }
  }

  private static async Task IgnoreTeardownAsync(Task pending) {
    try { await pending.WaitAsync(TimeSpan.FromSeconds(1), CancellationToken.None).ConfigureAwait(false); }
    catch (Exception error) when (IsTeardown(error)) { }
  }

  private static bool IsTeardown(Exception error)
    => error is OperationCanceledException or TimeoutException or IOException or InvalidDataException or SocketException
      or ObjectDisposedException or CodedException;
}
