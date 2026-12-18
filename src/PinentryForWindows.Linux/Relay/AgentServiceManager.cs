// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Errors;
using PinentryForWindows.Linux.Security;

namespace PinentryForWindows.Linux.Relay;

[SupportedOSPlatform("linux")]
internal static partial class AgentServiceManager {
  private const int SIGTERM = 15;
  private const string SERVICE_NAME = "pfw-agent-relay.service";

  public static string DefaultSocketPath(string? xdgRuntimeDir = null, uint? uid = null) {
    var runtimeDir = xdgRuntimeDir ?? Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
    if (!string.IsNullOrWhiteSpace(runtimeDir) &&
        runtimeDir.StartsWith('/') &&
        !string.Equals(runtimeDir, "/mnt", StringComparison.Ordinal) &&
        !runtimeDir.StartsWith("/mnt/", StringComparison.Ordinal)) {
      return Path.Combine(runtimeDir, "pfw", "S.gpg-agent");
    }

    var effectiveUid = uid ?? NativeGetUid();
    return $"/tmp/pfw-{effectiveUid}/S.gpg-agent";
  }

  /// <summary>The SSH agent socket lives next to the gpg-agent one.</summary>
  public static string SshSocketPathFor(string socketPath)
    => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(socketPath)) ?? "/", "S.ssh-agent");

  /// <summary>
  ///   Runs the relay in the foreground. It records itself, so that <c>status</c> and <c>stop</c> also find a relay
  ///   that systemd or a terminal started.
  /// </summary>
  public static async Task RunAsync(RelayIdentity identity, string relayDirectory, string socketPath, bool ssh,
    CancellationToken ct) {
    var fullRelayDir = Path.GetFullPath(relayDirectory);
    var fullSocketPath = Path.GetFullPath(socketPath);
    var sshSocketPath = ssh ? SshSocketPathFor(fullSocketPath) : null;
    try {
      await AgentSocketRelay.RunAsync(identity, fullSocketPath, sshSocketPath, ct, onListening: async token =>
      {
        WritePidRecord(fullRelayDir, new AgentPidRecord(Environment.ProcessId, fullSocketPath, sshSocketPath));
        await GnuPgForwarding.LinkIfForwardingAsync(fullSocketPath, token).ConfigureAwait(false);
      }).ConfigureAwait(false);
    }
    finally { DeleteOwnPidFile(fullRelayDir); }
  }

  public static async Task<int> StartAsync(RelayIdentity identity, string relayDirectory, string socketPath, bool ssh,
    CancellationToken ct) {
    var fullRelayDir = Path.GetFullPath(relayDirectory);
    var fullSocketPath = Path.GetFullPath(socketPath);
    AgentSocketRelay.ValidateSocketPath(fullSocketPath);
    identity.EnsureCurrent();

    if (TryGetRunning(fullRelayDir, out var running)) {
      Console.WriteLine($"Agent relay is already running ({running.Describe()}).");
      if (!ssh ||
          running.SshSocketPath is not null) {
        return 0;
      }

      Console.WriteLine("It does not serve the SSH agent; run pfw-relay agent stop, then start it again with --ssh.");
      return 1;
    }

    var sshSocketPath = ssh ? SshSocketPathFor(fullSocketPath) : null;
    // Without this check, the readiness probe would reach the other listener and report success.
    if (GnuPgForwarding.IsListening(fullSocketPath) ||
        sshSocketPath is not null && GnuPgForwarding.IsListening(sshSocketPath)) {
      throw new CodedException(ErrorCode.SocketInUse);
    }

    var record = await LaunchAsync(fullRelayDir, fullSocketPath, sshSocketPath, ct).ConfigureAwait(false);
    Console.WriteLine($"Agent relay started ({record.Describe()}).");
    WriteSshHint(record.SshSocketPath);
    if (!identity.IsBrokerPinned) {
      // The relay picks the pin up on the next connection, so starting before pairing stays possible.
      PfwErrorReporter.Report(ErrorCode.BrokerNotPinned,
        "the relay is running, but connections will fail until a broker certificate is pinned");
    }

    return 0;
  }

  private static void WriteSshHint(string? sshSocketPath) {
    if (sshSocketPath is null) {
      return;
    }

    Console.WriteLine("To use the Windows SSH keys, add this line to your shell profile:");
    Console.WriteLine($"  export SSH_AUTH_SOCK=\"{sshSocketPath}\"");
  }

  private static async Task<AgentPidRecord> LaunchAsync(string fullRelayDir, string fullSocketPath,
    string? sshSocketPath, CancellationToken ct) {
    // A caller that captures the output waits until every copy of its pipes is closed, so the background process must
    // not keep them. A terminal or a log file stays attached: later connection errors are still worth seeing there.
    var detachErrors = IsPipe("/proc/self/fd/2");
    var start = new ProcessStartInfo(RelayExecutable.Path) {
      UseShellExecute = false,
      RedirectStandardInput = true,
      RedirectStandardOutput = true,
      RedirectStandardError = detachErrors
    };
    start.ArgumentList.Add("agent");
    start.ArgumentList.Add("run");
    start.ArgumentList.Add(fullSocketPath);
    start.ArgumentList.Add("--dir");
    start.ArgumentList.Add(fullRelayDir);
    if (sshSocketPath is not null) {
      start.ArgumentList.Add("--ssh");
    }

    using var process = Process.Start(start) ?? throw new CodedException(ErrorCode.AgentRelayStartFailed);
    var record = new AgentPidRecord(process.Id, fullSocketPath, sshSocketPath);

    // The SSH socket is opened last, so it is the one that tells when the relay is ready.
    var ready = await WaitForSocketReadyAsync(process, sshSocketPath ?? fullSocketPath, ct).ConfigureAwait(false);
    if (!ready) {
      if (detachErrors &&
          process.HasExited) {
        await Console.Error.WriteAsync(await process.StandardError.ReadToEndAsync(ct).ConfigureAwait(false))
          .ConfigureAwait(false);
      }

      throw new CodedException(ErrorCode.AgentRelayStartFailed, process.HasExited
        ? string.Create(CultureInfo.InvariantCulture,
          $"the background process exited right away with code {process.ExitCode}; its own error is shown above")
        : "the background process did not open its socket within 3 seconds");
    }

    WritePidRecord(fullRelayDir, record);
    return record;
  }

  private static bool IsPipe(string descriptorPath) {
    try {
      return new FileInfo(descriptorPath).LinkTarget is { } target &&
             (target.StartsWith("pipe:", StringComparison.Ordinal) ||
              target.StartsWith("socket:", StringComparison.Ordinal));
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
  }

  public static async Task<int> StopAsync(string relayDirectory, CancellationToken ct) {
    var fullRelayDir = Path.GetFullPath(relayDirectory);
    if (!TryGetRunning(fullRelayDir, out var running)) {
      DeletePidFile(fullRelayDir);
      Console.WriteLine("Agent relay is not running.");
      return 0;
    }

    _ = NativeKill(running.Pid, SIGTERM);
    try {
      using var process = Process.GetProcessById(running.Pid);
      using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
      deadline.CancelAfter(TimeSpan.FromSeconds(3));
      try { await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false); }
      catch (OperationCanceledException) when (!ct.IsCancellationRequested) {
        if (!process.HasExited) {
          process.Kill(true);
        }
      }
    }
    catch (Exception error) when (error is ArgumentException or InvalidOperationException) { }

    DeletePidFile(fullRelayDir);
    Console.WriteLine("Agent relay stopped.");
    return 0;
  }

  public static int Status(string relayDirectory) {
    var fullRelayDir = Path.GetFullPath(relayDirectory);
    if (TryGetRunning(fullRelayDir, out var running)) {
      Console.WriteLine($"Agent relay running ({running.Describe()}).");
      return 0;
    }

    DeletePidFile(fullRelayDir);
    Console.WriteLine("Agent relay is not running.");
    return 1;
  }

  public static async Task<int> InstallSystemdServiceAsync(string relayDirectory, string socketPath, bool ssh,
    CancellationToken ct) {
    var fullRelayDir = Path.GetFullPath(relayDirectory);
    var fullSocketPath = Path.GetFullPath(socketPath);
    AgentSocketRelay.ValidateSocketPath(fullSocketPath);

    var executable = RelayExecutable.Path;
    var unitPath = SystemdUnitPath();
    var unitDirectory = Path.GetDirectoryName(unitPath) ??
                        throw new CodedException(ErrorCode.FileAccessFailed,
                          "the systemd user unit directory could not be determined");
    Directory.CreateDirectory(unitDirectory);
    // One unit serves both sockets, so installing again must not silently drop the SSH one.
    if (!ssh &&
        TryReadSystemdUnit() is { } installed &&
        UnitServesSsh(installed)) {
      ssh = true;
      Console.WriteLine("Keeping the SSH agent socket that the service already serves.");
      Console.WriteLine("To drop it, run pfw-relay agent service uninstall, then install again.");
    }

    await File.WriteAllTextAsync(unitPath, FormatSystemdUnit(executable, fullSocketPath, fullRelayDir, ssh),
      Encoding.UTF8, ct).ConfigureAwait(false);

    var hasSystemd = Directory.Exists("/run/systemd/system");
    if (hasSystemd) {
      // A relay started by hand would keep the socket and make the service fail over and over.
      _ = await TryRunSystemctlAsync(ct, "--user", "stop", SERVICE_NAME).ConfigureAwait(false);
      if (TryGetRunning(fullRelayDir, out var _)) {
        _ = await StopAsync(fullRelayDir, ct).ConfigureAwait(false);
      }
    }

    // An installed service may still run with the previous options, and 'enable --now' leaves a running one alone.
    if (hasSystemd &&
        await TryRunSystemctlAsync(ct, "--user", "daemon-reload").ConfigureAwait(false) &&
        await TryRunSystemctlAsync(ct, "--user", "enable", SERVICE_NAME).ConfigureAwait(false) &&
        await TryRunSystemctlAsync(ct, "--user", "restart", SERVICE_NAME).ConfigureAwait(false)) {
      Console.WriteLine($"Installed and started systemd user service: {unitPath}");
      Console.WriteLine($"Check it with: systemctl --user status {SERVICE_NAME}");
    }
    else {
      Console.WriteLine($"Wrote systemd user service: {unitPath}");
      Console.WriteLine("Enable it once systemd is active with:");
      Console.WriteLine($"  systemctl --user daemon-reload && systemctl --user enable --now {SERVICE_NAME}");
    }

    WriteSshHint(ssh ? SshSocketPathFor(fullSocketPath) : null);
    return 0;
  }

  public static async Task<int> UninstallSystemdServiceAsync(CancellationToken ct) {
    var unitPath = SystemdUnitPath();
    if (Directory.Exists("/run/systemd/system")) {
      _ = await TryRunSystemctlAsync(ct, "--user", "disable", "--now", SERVICE_NAME).ConfigureAwait(false);
    }

    if (File.Exists(unitPath)) {
      File.Delete(unitPath);
    }

    if (Directory.Exists("/run/systemd/system")) {
      _ = await TryRunSystemctlAsync(ct, "--user", "daemon-reload").ConfigureAwait(false);
    }

    Console.WriteLine("Removed systemd user service.");
    return 0;
  }

  internal static string FormatSystemdUnit(string executablePath, string socketPath, string relayDirectory, bool ssh) {
    var exec = $"{QuoteSystemdArg(executablePath)} agent run {QuoteSystemdArg(socketPath)} " +
               $"--dir {QuoteSystemdArg(relayDirectory)}{(ssh ? " --ssh" : string.Empty)}";
    return string.Join('\n',
      "[Unit]",
      "Description=Pinentry for Windows WSL2 agent relay",
      "After=default.target",
      string.Empty,
      "[Service]",
      "Type=simple",
      $"ExecStart={exec}",
      "Restart=on-failure",
      "RestartSec=2",
      string.Empty,
      "[Install]",
      "WantedBy=default.target",
      string.Empty);
  }

  internal static string SerializePidRecord(AgentPidRecord record)
    => string.Create(CultureInfo.InvariantCulture, $"{record.Pid}\n{record.SocketPath}\n{record.SshSocketPath}\n");

  internal static bool TryParsePidRecord(string content, out AgentPidRecord record) {
    var lines = content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
    if (lines.Length >= 2 &&
        int.TryParse(lines[0], NumberStyles.None, CultureInfo.InvariantCulture, out var pid) &&
        pid > 0 &&
        !string.IsNullOrWhiteSpace(lines[1])) {
      record = new AgentPidRecord(pid, lines[1], lines.Length >= 3 ? lines[2] : null);
      return true;
    }

    record = default;
    return false;
  }

  private static async Task<bool> WaitForSocketReadyAsync(Process process, string socketPath, CancellationToken ct) {
    var deadline = DateTime.UtcNow.AddSeconds(3);
    while (DateTime.UtcNow < deadline) {
      ct.ThrowIfCancellationRequested();
      if (process.HasExited) {
        return false;
      }

      if (File.Exists(socketPath)) {
        try {
          using var probe = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
          using var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
          connectTimeout.CancelAfter(TimeSpan.FromMilliseconds(200));
          await probe.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), connectTimeout.Token)
            .ConfigureAwait(false);
          return true;
        }
        catch (Exception error) when (error is SocketException or OperationCanceledException &&
                                      !ct.IsCancellationRequested) { }
      }

      await Task.Delay(TimeSpan.FromMilliseconds(50), ct).ConfigureAwait(false);
    }

    return false;
  }

  internal static bool SystemdUnitExists()
    => File.Exists(SystemdUnitPath());

  internal static string? TryReadSystemdUnit() {
    try { return File.ReadAllText(SystemdUnitPath(), Encoding.UTF8); }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
  }

  internal static bool UnitStarts(string unit, string executablePath)
    => unit.Contains($"ExecStart={QuoteSystemdArg(executablePath)} ", StringComparison.Ordinal);

  internal static bool UnitServesSsh(string unit)
    => unit.Split('\n').Any(static line => line.StartsWith("ExecStart=", StringComparison.Ordinal) &&
                                           line.TrimEnd().EndsWith(" --ssh", StringComparison.Ordinal));

  internal static bool HasStalePidFile(string relayDirectory) {
    var fullDir = Path.GetFullPath(relayDirectory);
    return File.Exists(PidPath(fullDir)) && !TryGetRunning(fullDir, out var _);
  }

  internal static bool TryGetRunning(string relayDirectory, out AgentPidRecord record) {
    var pidPath = PidPath(relayDirectory);
    if (!File.Exists(pidPath)) {
      record = default;
      return false;
    }

    try {
      var text = File.ReadAllText(pidPath, Encoding.UTF8);
      if (!TryParsePidRecord(text, out var parsed) ||
          !IsRelayProcess(parsed.Pid)) {
        record = default;
        return false;
      }

      record = parsed;
      return true;
    }
    catch (IOException) {
      record = default;
      return false;
    }
  }

  private static bool IsRelayProcess(int pid) {
    var cmdlinePath = $"/proc/{pid}/cmdline";
    if (!File.Exists(cmdlinePath)) {
      return false;
    }

    try {
      var raw = File.ReadAllText(cmdlinePath, Encoding.UTF8);
      return raw.Contains("pfw-relay", StringComparison.OrdinalIgnoreCase) ||
             raw.Contains("PinentryForWindows.Relay", StringComparison.OrdinalIgnoreCase);
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException) {
      return false;
    }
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

  private static string QuoteSystemdArg(string value)
    => '"' + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) +
       '"';

  private static string SystemdUnitPath()
    => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
      ".config", "systemd", "user", SERVICE_NAME);

  private static void WritePidRecord(string relayDirectory, AgentPidRecord record) {
    Directory.CreateDirectory(relayDirectory);
    var pidPath = PidPath(relayDirectory);
    File.WriteAllText(pidPath, SerializePidRecord(record), Encoding.UTF8);
    File.SetUnixFileMode(pidPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
  }

  private static void DeleteOwnPidFile(string relayDirectory) {
    if (TryGetRunning(relayDirectory, out var running) &&
        running.Pid == Environment.ProcessId) {
      DeletePidFile(relayDirectory);
    }
  }

  internal static void DeletePidFile(string relayDirectory) {
    var pidPath = PidPath(relayDirectory);
    try {
      if (File.Exists(pidPath)) {
        File.Delete(pidPath);
      }
    }
    catch (IOException) { }
  }

  private static string PidPath(string relayDirectory)
    => Path.Combine(relayDirectory, "agent-relay.pid");

  [LibraryImport("libc", EntryPoint = "kill", SetLastError = true)]
  private static partial int NativeKill(int pid, int sig);

  [LibraryImport("libc", EntryPoint = "getuid")]
  private static partial uint NativeGetUid();

  internal readonly record struct AgentPidRecord(int Pid, string SocketPath, string? SshSocketPath = null) {
    public string Describe() {
      var ssh = SshSocketPath is null ? string.Empty : $", SSH socket {SshSocketPath}";
      return string.Create(CultureInfo.InvariantCulture, $"PID {Pid}, socket {SocketPath}{ssh}");
    }
  }
}
