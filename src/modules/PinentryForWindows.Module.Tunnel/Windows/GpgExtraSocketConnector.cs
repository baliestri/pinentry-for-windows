// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using PinentryForWindows.Contracts.Errors;

namespace PinentryForWindows.Module.Tunnel.Windows;

internal static class GpgExtraSocketConnector {
  private const int NONCE_LENGTH = 16;
  private const int MAX_SOCKET_FILE_BYTES = 64;
  private readonly static TimeSpan _connectTimeout = TimeSpan.FromSeconds(5);

  public static async Task<NetworkStream> ConnectAsync(string? explicitSocketPath, CancellationToken ct) {
    var socketPath = string.IsNullOrWhiteSpace(explicitSocketPath)
      ? await ResolveExtraSocketPathAsync(ct).ConfigureAwait(false)
      : Path.GetFullPath(explicitSocketPath);

    try {
      try { return await ConnectToSocketFileAsync(socketPath, ct).ConfigureAwait(false); }
      catch (Exception error) when (string.IsNullOrWhiteSpace(explicitSocketPath) &&
                                    error is FileNotFoundException or DirectoryNotFoundException or SocketException) {
        await LaunchGpgAgentAsync(ct).ConfigureAwait(false);
        return await ConnectToSocketFileAsync(socketPath, ct).ConfigureAwait(false);
      }
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException or SocketException ||
                                  error is OperationCanceledException && !ct.IsCancellationRequested) {
      throw new CodedException(ErrorCode.AgentSocketUnavailable, null, error);
    }
  }

  internal static (int Port, byte[] Nonce) ParseSocketFile(ReadOnlySpan<byte> content) {
    if (content.Length > MAX_SOCKET_FILE_BYTES) {
      throw new CodedException(ErrorCode.AgentSocketInvalid, "the file is unexpectedly large");
    }

    var newline = content.IndexOf((byte)'\n');
    if (newline <= 0) {
      throw new CodedException(ErrorCode.AgentSocketInvalid, "the port line is missing");
    }

    var portSpan = content[..newline];
    if (portSpan.Length > 0 &&
        portSpan[^1] == (byte)'\r') {
      portSpan = portSpan[..^1];
    }

    var portText = Encoding.ASCII.GetString(portSpan);
    if (!int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out var port) ||
        port is < 1 or > 65535) {
      throw new CodedException(ErrorCode.AgentSocketInvalid, "the TCP port is invalid");
    }

    var nonceSpan = content[(newline + 1)..];
    if (nonceSpan.Length != NONCE_LENGTH) {
      throw new CodedException(ErrorCode.AgentSocketInvalid, "the 16-byte nonce is missing");
    }

    return (port, nonceSpan.ToArray());
  }

  private static async Task<NetworkStream> ConnectToSocketFileAsync(string socketPath, CancellationToken ct) {
    var fileBytes = await File.ReadAllBytesAsync(socketPath, ct).ConfigureAwait(false);
    int port;
    byte[] nonce;
    try {
      (port, nonce) = ParseSocketFile(fileBytes);
    }
    finally { CryptographicOperations.ZeroMemory(fileBytes); }

    var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
    try {
      using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
      deadline.CancelAfter(_connectTimeout);
      await socket.ConnectAsync(new IPEndPoint(IPAddress.Loopback, port), deadline.Token).ConfigureAwait(false);

      var stream = new NetworkStream(socket, true);
      try {
        await stream.WriteAsync(nonce, deadline.Token).ConfigureAwait(false);
        await stream.FlushAsync(deadline.Token).ConfigureAwait(false);
        return stream;
      }
      catch {
        await stream.DisposeAsync().ConfigureAwait(false);
        throw;
      }
    }
    catch {
      socket.Dispose();
      throw;
    }
    finally { CryptographicOperations.ZeroMemory(nonce); }
  }

  internal static async Task<string> ResolveExtraSocketPathAsync(CancellationToken ct) {
    var output = await InvokeGpgConfAsync(ct, "--list-dirs", "agent-extra-socket").ConfigureAwait(false);
    if (string.IsNullOrWhiteSpace(output)) {
      throw new CodedException(ErrorCode.GpgConfFailed);
    }

    return Uri.UnescapeDataString(output.Trim()).Replace('/', Path.DirectorySeparatorChar);
  }

  internal static async Task LaunchGpgAgentAsync(CancellationToken ct)
    => _ = await InvokeGpgConfAsync(ct, "--launch", "gpg-agent").ConfigureAwait(false);

  private static async Task<string?> InvokeGpgConfAsync(CancellationToken ct, params string[] arguments) {
    var start = new ProcessStartInfo("gpgconf") {
      UseShellExecute = false,
      CreateNoWindow = true,
      RedirectStandardInput = true,
      RedirectStandardOutput = true,
      RedirectStandardError = true
    };
    foreach (var argument in arguments) start.ArgumentList.Add(argument);

    Process? started;
    try { started = ChildProcessGate.Start(start); }
    catch (Win32Exception error) { throw new CodedException(ErrorCode.GpgConfNotFound, null, error); }

    using var process = started ?? throw new CodedException(ErrorCode.GpgConfNotFound);
    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
    deadline.CancelAfter(_connectTimeout);
    try {
      // In a session, stdin belongs to the client, so gpgconf gets an empty one of its own.
      process.StandardInput.Close();
      var stdout = process.StandardOutput.ReadToEndAsync(deadline.Token);
      var stderr = process.StandardError.ReadToEndAsync(deadline.Token);
      await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
      await stderr.ConfigureAwait(false);
      var output = await stdout.ConfigureAwait(false);
      return process.ExitCode == 0 ? output : null;
    }
    catch (OperationCanceledException error) when (!ct.IsCancellationRequested) {
      if (!process.HasExited) {
        process.Kill(true);
      }

      throw new CodedException(ErrorCode.GpgConfFailed, null, error);
    }
  }
}
