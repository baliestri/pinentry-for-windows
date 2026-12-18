// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Win32;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Windows.Cache;

namespace PinentryForWindows.Windows.Broker;

internal static class BrokerProcessManager {
  private const string RUN_KEY_PATH = @"Software\Microsoft\Windows\CurrentVersion\Run";
  private const string RUN_VALUE_NAME = "PinentryForWindowsBroker";

  public static string DefaultBrokerDirectory => Path.Combine(PinentryPaths.DataDirectory, "broker");

  public static async Task<int> StartAsync(string brokerDirectory, BrokerOptions options, CancellationToken ct) {
    var fullDir = Path.GetFullPath(brokerDirectory);
    if (TryGetRunning(fullDir, out var running)) {
      Console.WriteLine($"Broker is already running (PID {running.Pid}).");
      return 0;
    }

    EnsureBrokerPrerequisites(fullDir);

    var executable = Environment.ProcessPath ?? throw new CodedException(ErrorCode.ExecutablePathUnavailable);
    var start = new ProcessStartInfo(executable) {
      UseShellExecute = false,
      CreateNoWindow = true,
      WindowStyle = ProcessWindowStyle.Hidden
    };
    start.ArgumentList.Add("broker");
    start.ArgumentList.Add("run");
    start.ArgumentList.Add(fullDir);
    foreach (var argument in options.ToArguments()) start.ArgumentList.Add(argument);

    var startedAt = DateTime.UtcNow;
    using var process = ChildProcessGate.StartBackground(start) ??
                        throw new CodedException(ErrorCode.BrokerStartFailed);
    var record = new BrokerPidRecord(process.Id, process.StartTime.ToUniversalTime().Ticks, options.EnableGpgAgent,
      options.EnableSshAgent);
    WritePidRecord(fullDir, record);

    await Task.Delay(TimeSpan.FromMilliseconds(500), ct).ConfigureAwait(false);
    if (process.HasExited) {
      DeletePidFile(fullDir);
      // The child is hidden, so its log is the only place that says why it stopped.
      throw new BrokerErrorLog(fullDir).ReadLast() is { } last && last.TimeUtc >= startedAt.AddMilliseconds(-1)
        ? new CodedException(last.Code)
        : new CodedException(ErrorCode.BrokerStartFailed, string.Create(CultureInfo.InvariantCulture,
          $"the background process exited right away with code {process.ExitCode}"));
    }

    Console.WriteLine($"Broker started (PID {process.Id}).");
    return 0;
  }

  public static int Stop(string brokerDirectory) {
    var fullDir = Path.GetFullPath(brokerDirectory);
    if (!TryGetRunning(fullDir, out var running)) {
      DeletePidFile(fullDir);
      Console.WriteLine("Broker is not running.");
      return 0;
    }

    try {
      using var process = Process.GetProcessById(running.Pid);
      if (MatchesBrokerProcess(process, running)) {
        process.Kill(true);
        process.WaitForExit(3000);
      }
    }
    catch (Exception error) when (error is ArgumentException or InvalidOperationException) { }

    DeletePidFile(fullDir);
    Console.WriteLine("Broker stopped.");
    return 0;
  }

  public static int Status(string brokerDirectory) {
    var fullDir = Path.GetFullPath(brokerDirectory);
    if (TryGetRunning(fullDir, out var running)) {
      Console.WriteLine($"Broker running ({running.Describe()}).");
      return 0;
    }

    DeletePidFile(fullDir);
    Console.WriteLine("Broker is not running.");
    return 1;
  }

  public static int EnableAutostart(string brokerDirectory, BrokerOptions options) {
    var executable = Environment.ProcessPath ?? throw new CodedException(ErrorCode.ExecutablePathUnavailable);
    var command = FormatAutostartCommand(executable, Path.GetFullPath(brokerDirectory), options);
    using var key = Registry.CurrentUser.CreateSubKey(RUN_KEY_PATH) ??
                    throw new CodedException(ErrorCode.AutostartEntryInvalid,
                      "the HKCU Run registry key could not be opened");
    key.SetValue(RUN_VALUE_NAME, command, RegistryValueKind.String);
    Console.WriteLine("Broker autostart enabled for this Windows user.");
    return 0;
  }

  public static int DisableAutostart() {
    using var key = Registry.CurrentUser.OpenSubKey(RUN_KEY_PATH, true);
    if (key?.GetValue(RUN_VALUE_NAME) is not string current) {
      Console.WriteLine("Broker autostart is not configured.");
      return 0;
    }

    if (!current.Contains("broker ", StringComparison.OrdinalIgnoreCase) &&
        !current.Contains("--broker", StringComparison.OrdinalIgnoreCase)) {
      throw new CodedException(ErrorCode.AutostartEntryInvalid,
        "the PinentryForWindowsBroker value in HKCU Run does not start this program, so it was left untouched");
    }

    key.DeleteValue(RUN_VALUE_NAME, false);
    Console.WriteLine("Broker autostart disabled.");
    return 0;
  }

  internal static string? GetAutostartCommand() {
    using var key = Registry.CurrentUser.OpenSubKey(RUN_KEY_PATH, false);
    return key?.GetValue(RUN_VALUE_NAME) as string;
  }

  /// <summary>
  ///   Broker directory of an autostart entry in the form <c>"exe" --broker "dir"</c>, written by releases before
  ///   v2.2.0 and rejected by the current command line. Another executable may be older and still accept it.
  /// </summary>
  internal static string? LegacyAutostartDirectory(string command, string executablePath) {
    var prefix = "\"" + executablePath + "\" --broker \"";
    return command.Length > prefix.Length + 1 &&
           command.EndsWith('"') &&
           command.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
      ? command[prefix.Length..^1]
      : null;
  }

  internal static bool HasStalePidFile(string brokerDirectory) {
    var fullDir = Path.GetFullPath(brokerDirectory);
    return File.Exists(PidPath(fullDir)) && !TryGetRunning(fullDir, out var _);
  }

  internal static string FormatAutostartCommand(string executablePath, string brokerDirectory, BrokerOptions options) {
    var builder = new StringBuilder();
    builder.Append('"').Append(executablePath).Append("\" broker start \"").Append(brokerDirectory).Append('"');
    foreach (var argument in options.ToArguments())
      if (argument.StartsWith("--", StringComparison.Ordinal)) {
        builder.Append(' ').Append(argument);
      }
      else {
        builder.Append(" \"").Append(argument).Append('"');
      }

    return builder.ToString();
  }

  internal static string SerializePidRecord(BrokerPidRecord record)
    => string.Create(CultureInfo.InvariantCulture,
      $"{record.Pid}\n{record.StartTimeUtcTicks}\n{(record.EnableGpgAgent ? "1" : "0")}\n{(record.EnableSshAgent ? "1" : "0")}\n");

  internal static bool TryParsePidRecord(string content, out BrokerPidRecord record) {
    var lines = content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
    if (lines.Length >= 3 &&
        int.TryParse(lines[0], NumberStyles.None, CultureInfo.InvariantCulture, out var pid) &&
        pid > 0 &&
        long.TryParse(lines[1], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks) &&
        ticks > 0) {
      var enableAgent = string.Equals(lines[2], "1", StringComparison.Ordinal);
      // Releases without SSH forwarding write only three lines.
      var enableSsh = lines.Length >= 4 && string.Equals(lines[3], "1", StringComparison.Ordinal);
      record = new BrokerPidRecord(pid, ticks, enableAgent, enableSsh);
      return true;
    }

    record = default;
    return false;
  }

  internal static bool TryGetRunning(string brokerDirectory, out BrokerPidRecord record) {
    var pidPath = PidPath(brokerDirectory);
    if (!File.Exists(pidPath)) {
      record = default;
      return false;
    }

    try {
      var text = File.ReadAllText(pidPath, Encoding.UTF8);
      if (!TryParsePidRecord(text, out var parsed)) {
        record = default;
        return false;
      }

      using var process = Process.GetProcessById(parsed.Pid);
      if (!MatchesBrokerProcess(process, parsed)) {
        record = default;
        return false;
      }

      record = parsed;
      return true;
    }
    catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException) {
      record = default;
      return false;
    }
  }

  private static bool MatchesBrokerProcess(Process process, BrokerPidRecord record) {
    if (process.HasExited) {
      return false;
    }

    if (process.StartTime.ToUniversalTime().Ticks != record.StartTimeUtcTicks) {
      return false;
    }

    var name = process.ProcessName;
    return name.StartsWith("pfw", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(name, "PinentryForWindows", StringComparison.OrdinalIgnoreCase);
  }

  private static void EnsureBrokerPrerequisites(string brokerDirectory) {
    using var registration = Registry.LocalMachine.OpenSubKey(
      @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Virtualization\GuestCommunicationServices\" +
      HyperVEndpoint.ServiceId);
    if (registration is null) {
      throw new CodedException(ErrorCode.HyperVServiceNotRegistered);
    }

    var identity = new BrokerIdentity(brokerDirectory);
    var expiry = identity.ServerCertificateExpiry();
    if (expiry is not null &&
        CertificateLifetime.IsExpired(expiry.Value, DateTime.UtcNow)) {
      throw new CodedException(ErrorCode.BrokerCertificateExpired);
    }
  }

  private static void WritePidRecord(string brokerDirectory, BrokerPidRecord record) {
    Directory.CreateDirectory(brokerDirectory);
    File.WriteAllText(PidPath(brokerDirectory), SerializePidRecord(record), Encoding.UTF8);
  }

  internal static void DeletePidFile(string brokerDirectory) {
    var pidPath = PidPath(brokerDirectory);
    try {
      if (File.Exists(pidPath)) {
        File.Delete(pidPath);
      }
    }
    catch (IOException) { }
  }

  private static string PidPath(string brokerDirectory)
    => Path.Combine(brokerDirectory, "broker.pid");

  internal readonly record struct BrokerPidRecord(
    int Pid,
    long StartTimeUtcTicks,
    bool EnableGpgAgent,
    bool EnableSshAgent = false
  ) {
    public string Describe()
      => string.Create(CultureInfo.InvariantCulture,
        $"PID {Pid}, gpg-agent-extra: {State(EnableGpgAgent)}, ssh-agent: {State(EnableSshAgent)}");

    private static string State(bool enabled)
      => enabled ? "enabled" : "disabled";
  }
}
