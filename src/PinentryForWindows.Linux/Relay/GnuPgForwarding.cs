// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Text;

namespace PinentryForWindows.Linux.Relay;

/// <summary>
///   Connects the local <c>gpg</c> to the relay socket. This applies only when <c>gpg.conf</c> says
///   <c>no-autostart</c>, which is how a user states that gpg must not run an agent of its own.
/// </summary>
[SupportedOSPlatform("linux")]
internal static class GnuPgForwarding {
  public enum LinkState {
    Linked,
    Missing,
    PointsElsewhere,
    Occupied
  }

  private const string NO_AUTOSTART = "no-autostart";

  public static bool IsForwardingMode(string homeDirectory)
    => HasNoAutostart(Path.Combine(homeDirectory, "gpg.conf"));

  /// <summary>gpg-agent does not know <c>no-autostart</c> and refuses to start when its own file has it.</summary>
  public static bool HasMisplacedNoAutostart(string homeDirectory)
    => HasNoAutostart(Path.Combine(homeDirectory, "gpg-agent.conf"));

  /// <summary>Moves <c>no-autostart</c> from <c>gpg-agent.conf</c> to <c>gpg.conf</c>, keeping a backup.</summary>
  public static async Task MoveNoAutostartAsync(string homeDirectory, CancellationToken ct) {
    var encoding = new UTF8Encoding(false);
    var agentConfig = Path.Combine(homeDirectory, "gpg-agent.conf");
    var lines = await File.ReadAllLinesAsync(agentConfig, ct).ConfigureAwait(false);
    File.Copy(agentConfig, $"{agentConfig}.pfw-backup.{DateTime.UtcNow:yyyyMMddHHmmssfff}", true);
    await File.WriteAllLinesAsync(agentConfig, lines.Where(static line => !IsNoAutostart(line)), encoding, ct)
      .ConfigureAwait(false);

    if (!IsForwardingMode(homeDirectory)) {
      var gpgConfig = Path.Combine(homeDirectory, "gpg.conf");
      var existing = File.Exists(gpgConfig)
        ? await File.ReadAllLinesAsync(gpgConfig, ct).ConfigureAwait(false)
        : [];
      await File.WriteAllLinesAsync(gpgConfig, [.. existing, NO_AUTOSTART], encoding, ct).ConfigureAwait(false);
    }
  }

  public static LinkState Inspect(string agentSocketPath, string relaySocketPath) {
    var info = new FileInfo(agentSocketPath);
    if (info.LinkTarget is { } target) {
      if (string.Equals(target, relaySocketPath, StringComparison.Ordinal)) {
        return LinkState.Linked;
      }

      // A second relay, for example on a custom socket, must not take gpg away from one that is serving.
      return IsListening(agentSocketPath) ? LinkState.Occupied : LinkState.PointsElsewhere;
    }

    if (string.Equals(agentSocketPath, relaySocketPath, StringComparison.Ordinal)) {
      return LinkState.Linked;
    }

    return info.Exists && IsListening(agentSocketPath) ? LinkState.Occupied : LinkState.Missing;
  }

  /// <summary>Points gpg's agent socket at the relay. A live agent socket is never replaced.</summary>
  public static bool TryLink(string agentSocketPath, string relaySocketPath) {
    var state = Inspect(agentSocketPath, relaySocketPath);
    if (state is LinkState.Linked) {
      return true;
    }

    if (state is LinkState.Occupied) {
      return false;
    }

    try {
      var parent = Path.GetDirectoryName(agentSocketPath);
      if (!string.IsNullOrEmpty(parent) &&
          !Directory.Exists(parent)) {
        Directory.CreateDirectory(parent, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
      }

      File.Delete(agentSocketPath);
      File.CreateSymbolicLink(agentSocketPath, relaySocketPath);
      return true;
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException) {
      return false;
    }
  }

  public static bool IsListening(string socketPath) {
    if (!File.Exists(socketPath)) {
      return false;
    }

    try {
      using var probe = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
      probe.Connect(new UnixDomainSocketEndPoint(socketPath));
      return true;
    }
    catch (SocketException) {
      return false;
    }
  }

  /// <summary>Asks <c>gpgconf --list-dirs</c> for one directory or socket path.</summary>
  public static async Task<string?> TryResolveDirectoryAsync(string name, CancellationToken ct) {
    var start = new ProcessStartInfo("gpgconf") {
      UseShellExecute = false,
      RedirectStandardOutput = true,
      RedirectStandardError = true
    };
    start.ArgumentList.Add("--list-dirs");
    start.ArgumentList.Add(name);
    try {
      using var process = Process.Start(start);
      if (process is null) {
        return null;
      }

      using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
      deadline.CancelAfter(TimeSpan.FromSeconds(5));
      var stdout = await process.StandardOutput.ReadToEndAsync(deadline.Token).ConfigureAwait(false);
      await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
      return process.ExitCode == 0 && !string.IsNullOrWhiteSpace(stdout) ? stdout.Trim() : null;
    }
    catch (Exception error) when (error is not OperationCanceledException || !ct.IsCancellationRequested) {
      return null;
    }
  }

  /// <summary>Links gpg to a relay that just started, when the configuration asks for it.</summary>
  public static async Task LinkIfForwardingAsync(string relaySocketPath, CancellationToken ct) {
    var homeDirectory = await TryResolveDirectoryAsync("homedir", ct).ConfigureAwait(false);
    if (homeDirectory is null ||
        !IsForwardingMode(homeDirectory)) {
      return;
    }

    var agentSocket = await TryResolveDirectoryAsync("agent-socket", ct).ConfigureAwait(false);
    if (agentSocket is null) {
      return;
    }

    await Console.Error.WriteLineAsync(TryLink(agentSocket, relaySocketPath)
      ? $"Linked gpg to the relay: {agentSocket}."
      : $"gpg is not linked to the relay: {agentSocket} is in use or cannot be written.").ConfigureAwait(false);
  }

  private static bool HasNoAutostart(string configPath) {
    try { return File.Exists(configPath) && File.ReadLines(configPath).Any(IsNoAutostart); }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
  }

  private static bool IsNoAutostart(string line)
    => string.Equals(line.Trim(), NO_AUTOSTART, StringComparison.Ordinal);
}
