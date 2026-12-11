// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace PinentryForWindows.Broker;

internal static class GpgExtraSocketConnector {
  private const int NONCE_LENGTH = 16;
  private const int MAX_SOCKET_FILE_BYTES = 64;
  private readonly static TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);

  public static async Task<NetworkStream> ConnectAsync(string? explicitSocketPath, CancellationToken ct) {
    var socketPath = string.IsNullOrWhiteSpace(explicitSocketPath)
      ? await ResolveExtraSocketPathAsync(ct).ConfigureAwait(false)
      : Path.GetFullPath(explicitSocketPath);

    try {
      return await ConnectToSocketFileAsync(socketPath, ct).ConfigureAwait(false);
    }
    catch (Exception error) when (string.IsNullOrWhiteSpace(explicitSocketPath) &&
                                  error is FileNotFoundException or DirectoryNotFoundException or SocketException) {
      await LaunchGpgAgentAsync(ct).ConfigureAwait(false);
      return await ConnectToSocketFileAsync(socketPath, ct).ConfigureAwait(false);
    }
  }

  internal static (int Port, byte[] Nonce) ParseSocketFile(ReadOnlySpan<byte> content) {
    if (content.Length > MAX_SOCKET_FILE_BYTES) {
      throw new InvalidDataException("GnuPG Assuan socket file is unexpectedly large.");
    }

    var newline = content.IndexOf((byte)'\n');
    if (newline <= 0) {
      throw new InvalidDataException("GnuPG Assuan socket file is missing the port line.");
    }

    var portSpan = content[..newline];
    if (portSpan.Length > 0 &&
        portSpan[^1] == (byte)'\r') {
      portSpan = portSpan[..^1];
    }

    var portText = Encoding.ASCII.GetString(portSpan);
    if (!int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out var port) ||
        port is < 1 or > 65535) {
      throw new InvalidDataException("GnuPG Assuan socket file contains an invalid TCP port.");
    }

    var nonceSpan = content[(newline + 1)..];
    if (nonceSpan.Length != NONCE_LENGTH) {
      throw new InvalidDataException("GnuPG Assuan socket file does not contain a 16-byte nonce.");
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
      deadline.CancelAfter(ConnectTimeout);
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

  private static async Task<string> ResolveExtraSocketPathAsync(CancellationToken ct) {
    var output = await InvokeGpgConfAsync(ct, "--list-dirs", "agent-extra-socket").ConfigureAwait(false);
    if (string.IsNullOrWhiteSpace(output)) {
      throw new InvalidOperationException("GnuPG agent-extra-socket path could not be resolved.");
    }

    return Uri.UnescapeDataString(output.Trim()).Replace('/', Path.DirectorySeparatorChar);
  }

  private static async Task LaunchGpgAgentAsync(CancellationToken ct)
    => _ = await InvokeGpgConfAsync(ct, "--launch", "gpg-agent").ConfigureAwait(false);

  private static async Task<string?> InvokeGpgConfAsync(CancellationToken ct, params string[] arguments) {
    var start = new ProcessStartInfo("gpgconf") {
      UseShellExecute = false,
      CreateNoWindow = true,
      RedirectStandardOutput = true,
      RedirectStandardError = true
    };
    foreach (var argument in arguments) start.ArgumentList.Add(argument);

    Process? started;
    lock (ChildProcessGate.Sync) { started = Process.Start(start); }

    using var process = started ?? throw new InvalidOperationException("gpgconf could not start.");
    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
    deadline.CancelAfter(ConnectTimeout);
    try {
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

      throw new TimeoutException("gpgconf timed out.", error);
    }
  }
}
