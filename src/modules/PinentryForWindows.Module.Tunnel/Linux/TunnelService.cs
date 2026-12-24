// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Module.Tunnel.Commands;
using PinentryForWindows.Module.Tunnel.Config;

namespace PinentryForWindows.Module.Tunnel.Linux;

/// <summary>Runs the tunnel in the foreground, in the background or as a systemd user service.</summary>
[SupportedOSPlatform("linux")]
internal sealed partial class TunnelService(TunnelConfigStore store, string stateDirectory, string socketDirectory) {
  public const string UNIT_NAME = "pfw-tunnel.service";
  private const string LEGACY_UNIT_NAME = "pfw-agent-relay.service";
  private const int SIGTERM = 15;
  private readonly static TimeSpan _startLimit = TimeSpan.FromSeconds(3);

  public static TunnelService Default
    => new(TunnelConfigStore.Default, TunnelConfigStore.DefaultDirectory, TunnelSockets.DefaultDirectory());

  private string PidPath => Path.Combine(stateDirectory, "tunnel.pid");

  /// <summary>It records itself, so that status and stop also find a tunnel that systemd or a terminal started.</summary>
  public async Task RunAsync(IReadOnlyList<TunnelTarget> targets, CancellationToken ct) {
    var chosen = Choose(targets);
    _ = CoreProcess.Path;
    // A second one would replace the record, and stop would then no longer find the first.
    if (TryGetRunning(out var other)) {
      throw new CodedException(ErrorCode.SocketInUse, $"the tunnel is already running ({other.Describe()})");
    }

    try {
      await TunnelRelay.RunAsync(chosen.Select(target => (target, SocketFor(target))).ToArray(),
        static target => CoreProcess.Command("--channel", target.Protocol()), async token =>
        {
          WriteRecord(new TunnelPidRecord(Environment.ProcessId,
            chosen.Contains(TunnelTarget.Gpg) ? SocketFor(TunnelTarget.Gpg) : null,
            chosen.Contains(TunnelTarget.Ssh) ? SocketFor(TunnelTarget.Ssh) : null));
          if (chosen.Contains(TunnelTarget.Gpg)) {
            await GnuPgForwarding.LinkIfForwardingAsync(SocketFor(TunnelTarget.Gpg), token).ConfigureAwait(false);
          }
        }, ct).ConfigureAwait(false);
    }
    finally {
      if (TryGetRunning(out var running) &&
          running.Pid == Environment.ProcessId) {
        DeleteRecord();
      }
    }
  }

  public async Task<int> StartAsync(IReadOnlyList<TunnelTarget> targets, CancellationToken ct) {
    var chosen = Choose(targets);
    if (TryGetRunning(out var running)) {
      Console.WriteLine($"The tunnel is already running ({running.Describe()}).");
      if (chosen.All(target => running.SocketFor(target) is not null)) {
        return 0;
      }

      Console.WriteLine("It does not serve every target you asked for; run pfw tunnel stop, then start it again.");
      return 1;
    }

    if (chosen.Any(target => TunnelSockets.IsListening(SocketFor(target)))) {
      throw new CodedException(ErrorCode.SocketInUse);
    }

    // A caller that captures the output waits until every copy of its pipes is closed, so the background process must
    // not keep them. A terminal or a log file stays attached: later connection errors are still worth seeing there.
    var detachErrors = IsPipe("/proc/self/fd/2");
    var start = CoreProcess.Command(["tunnel", "run", .. chosen.Select(static target => target.Name())]);
    start.RedirectStandardInput = true;
    start.RedirectStandardOutput = true;
    start.RedirectStandardError = detachErrors;
    using var process = Process.Start(start) ?? throw new CodedException(ErrorCode.AgentRelayStartFailed);

    // The tunnel records itself once every socket is open, and status and stop depend on that record.
    if (await WaitForRecordAsync(process, ct).ConfigureAwait(false) is not { } record) {
      throw await StartFailureAsync(process, detachErrors, ct).ConfigureAwait(false);
    }

    Console.WriteLine($"The tunnel started ({record.Describe()}).");
    WriteSshHint(chosen);
    return 0;
  }

  public async Task<int> StopAsync(CancellationToken ct) {
    if (!TryGetRunning(out var running)) {
      DeleteRecord();
      Console.WriteLine("The tunnel is not running.");
      return 0;
    }

    _ = NativeKill(running.Pid, SIGTERM);
    try {
      using var process = Process.GetProcessById(running.Pid);
      using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
      deadline.CancelAfter(TimeSpan.FromSeconds(3));
      try { await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false); }
      catch (OperationCanceledException) when (!ct.IsCancellationRequested) { process.Kill(true); }
    }
    catch (Exception error) when (error is ArgumentException or InvalidOperationException) {
      /* It already ended. */
    }

    DeleteRecord();
    Console.WriteLine("The tunnel stopped.");
    return 0;
  }

  public async Task<int> InstallAsync(CancellationToken ct) {
    _ = Choose([]);
    var unitPath = UnitPath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    Directory.CreateDirectory(Path.GetDirectoryName(unitPath)!);
    await File.WriteAllTextAsync(unitPath, FormatUnit(CoreProcess.Path), ct).ConfigureAwait(false);

    var hasSystemd = Directory.Exists("/run/systemd/system");
    await RemoveUnitAsync(LEGACY_UNIT_NAME, hasSystemd, ct).ConfigureAwait(false);
    if (hasSystemd) {
      // A tunnel started by hand would keep the sockets and make the service fail over and over.
      _ = await TryRunSystemctlAsync(ct, "--user", "stop", UNIT_NAME).ConfigureAwait(false);
      if (TryGetRunning(out var _)) {
        _ = await StopAsync(ct).ConfigureAwait(false);
      }
    }

    if (hasSystemd &&
        await TryRunSystemctlAsync(ct, "--user", "daemon-reload").ConfigureAwait(false) &&
        await TryRunSystemctlAsync(ct, "--user", "enable", UNIT_NAME).ConfigureAwait(false) &&
        await TryRunSystemctlAsync(ct, "--user", "restart", UNIT_NAME).ConfigureAwait(false)) {
      Console.WriteLine($"Installed and started the systemd user service: {unitPath}");
      Console.WriteLine($"After enabling or disabling a target: systemctl --user restart {UNIT_NAME}");
    }
    else {
      Console.WriteLine($"Wrote the systemd user service: {unitPath}");
      Console.WriteLine("Enable it once systemd is active with:");
      Console.WriteLine($"  systemctl --user daemon-reload && systemctl --user enable --now {UNIT_NAME}");
    }

    WriteSshHint(store.Load().EnabledTargets());
    return 0;
  }

  public static async Task<int> UninstallAsync(CancellationToken ct) {
    await RemoveUnitAsync(UNIT_NAME, Directory.Exists("/run/systemd/system"), ct).ConfigureAwait(false);
    Console.WriteLine("Removed the systemd user service.");
    return 0;
  }

  public static string UnitPath(string home)
    => Path.Combine(home, ".config", "systemd", "user", UNIT_NAME);

  internal static string FormatUnit(string corePath)
    => string.Join('\n',
      "[Unit]",
      "Description=Pinentry for Windows tunnel",
      "After=default.target",
      string.Empty,
      "[Service]",
      "Type=simple",
      $"ExecStart={QuoteSystemdArg(corePath)} tunnel run",
      "Restart=on-failure",
      "RestartSec=2",
      string.Empty,
      "[Install]",
      "WantedBy=default.target",
      string.Empty);

  internal bool TryGetRunning(out TunnelPidRecord record) {
    record = default;
    try {
      return File.Exists(PidPath) &&
             TunnelPidRecord.TryParse(File.ReadAllText(PidPath), out record) &&
             IsTunnel(record.Pid);
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
  }

  private async Task<TunnelPidRecord?> WaitForRecordAsync(Process process, CancellationToken ct) {
    var clock = Stopwatch.StartNew();
    while (clock.Elapsed < _startLimit &&
           !process.HasExited) {
      if (TryGetRunning(out var record)) {
        return record;
      }

      await Task.Delay(TimeSpan.FromMilliseconds(50), ct).ConfigureAwait(false);
    }

    return null;
  }

  private static async Task<CodedException> StartFailureAsync(Process process, bool showErrors, CancellationToken ct) {
    if (!process.HasExited) {
      process.Kill(true);
      return new CodedException(ErrorCode.AgentRelayStartFailed,
        "the background process did not open its sockets in time");
    }

    if (showErrors) {
      await Console.Error.WriteAsync(await process.StandardError.ReadToEndAsync(ct).ConfigureAwait(false))
        .ConfigureAwait(false);
    }

    return new CodedException(ErrorCode.AgentRelayStartFailed, string.Create(CultureInfo.InvariantCulture,
      $"the background process exited right away with code {process.ExitCode}; its own error is shown above"));
  }

  private static async Task RemoveUnitAsync(string name, bool hasSystemd, CancellationToken ct) {
    var path = Path.Combine(Path.GetDirectoryName(
      UnitPath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)))!, name);
    if (!File.Exists(path)) {
      return;
    }

    if (hasSystemd) {
      _ = await TryRunSystemctlAsync(ct, "--user", "disable", "--now", name).ConfigureAwait(false);
    }

    File.Delete(path);
    if (hasSystemd) {
      _ = await TryRunSystemctlAsync(ct, "--user", "daemon-reload").ConfigureAwait(false);
    }
  }

  private void WriteSshHint(IReadOnlyList<TunnelTarget> targets) {
    var socket = SocketFor(TunnelTarget.Ssh);
    if (!targets.Contains(TunnelTarget.Ssh) ||
        !NeedsSshHint(socket, Environment.GetEnvironmentVariable("SSH_AUTH_SOCK"))) {
      return;
    }

    Console.WriteLine("To use the Windows SSH keys, add this line to your shell profile:");
    Console.WriteLine($"  export SSH_AUTH_SOCK=\"{socket}\"");
  }

  internal static bool NeedsSshHint(string socket, string? sshAuthSock)
    => !string.Equals(socket, sshAuthSock, StringComparison.Ordinal);

  private IReadOnlyList<TunnelTarget> Choose(IReadOnlyList<TunnelTarget> targets) {
    var chosen = targets.Count > 0 ? targets.Distinct().Order().ToArray() : store.Load().EnabledTargets();
    return chosen.Count > 0
      ? chosen
      : throw new CodedException(ErrorCode.InvalidOption,
        "no target is enabled; run 'pfw tunnel enable gpg' or 'pfw tunnel enable ssh' first");
  }

  private string SocketFor(TunnelTarget target)
    => TunnelSockets.PathFor(socketDirectory, target);

  private void WriteRecord(TunnelPidRecord record) {
    Directory.CreateDirectory(stateDirectory);
    File.WriteAllText(PidPath, record.Serialize());
    File.SetUnixFileMode(PidPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
  }

  private void DeleteRecord() {
    if (File.Exists(PidPath)) {
      File.Delete(PidPath);
    }
  }

  /// <summary>The process may be another one by now, so its program has to be the tunnel, not only mention it.</summary>
  private static bool IsTunnel(int pid)
    => File.ReadAllText($"/proc/{pid}/cmdline").Split('\0').Take(2)
      .Any(static part => Path.GetFileName(part).Contains("pfw-tunnel", StringComparison.Ordinal));

  private static bool IsPipe(string descriptorPath) {
    try {
      return new FileInfo(descriptorPath).LinkTarget is { } target &&
             (target.StartsWith("pipe:", StringComparison.Ordinal) ||
              target.StartsWith("socket:", StringComparison.Ordinal));
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
  }

  private static async Task<bool> TryRunSystemctlAsync(CancellationToken ct, params string[] arguments) {
    var start = new ProcessStartInfo("systemctl") {
      UseShellExecute = false,
      RedirectStandardOutput = true,
      RedirectStandardError = true
    };
    foreach (var argument in arguments) start.ArgumentList.Add(argument);

    try {
      using var process = Process.Start(start);
      if (process is null) {
        return false;
      }

      using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
      deadline.CancelAfter(TimeSpan.FromSeconds(5));
      await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
      return process.ExitCode == 0;
    }
    catch (Exception error) when (error is not OperationCanceledException || !ct.IsCancellationRequested) {
      return false;
    }
  }

  /// <summary>Quotes an argument of ExecStart, where % and $ also have a meaning of their own.</summary>
  private static string QuoteSystemdArg(string value)
    => '"' + value.Replace("\\", @"\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)
      .Replace("%", "%%", StringComparison.Ordinal).Replace("$", "$$", StringComparison.Ordinal) + '"';

  [LibraryImport("libc", EntryPoint = "kill")]
  private static partial int NativeKill(int pid, int signal);
}
