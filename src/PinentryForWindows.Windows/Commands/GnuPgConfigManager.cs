// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using PinentryForWindows.Contracts.Errors;

namespace PinentryForWindows.Windows.Commands;

internal static class GnuPgConfigManager {
  private const string PREVIOUS_PREFIX = "# pinentry-for-windows previous-pinentry-program: ";
  private readonly static TimeSpan CommandTimeout = TimeSpan.FromSeconds(5);
  private readonly static UTF8Encoding Utf8NoBom = new(false);

  public static Task<string?> TryResolveHomeDirectoryAsync(CancellationToken ct)
    => TryResolveDirAsync("homedir", ct);

  public static Task<string?> TryResolveExtraSocketPathAsync(CancellationToken ct)
    => TryResolveDirAsync("agent-extra-socket", ct);

  public static string FormatPinentryLine(string executablePath) {
    var fullPath = Path.GetFullPath(executablePath);
    var normalized = fullPath.Replace('\\', '/');
    if (normalized.Contains('"', StringComparison.Ordinal)) {
      throw new CodedException(ErrorCode.ExecutablePathUnavailable, "the executable path contains double quotes");
    }

    var formatted = normalized.Any(char.IsWhiteSpace) ? $"\"{normalized}\"" : normalized;
    return $"pinentry-program {formatted}";
  }

  public static async Task<string?> ReadConfiguredPinentryAsync(string homeDirectory, CancellationToken ct) {
    var configPath = Path.Combine(homeDirectory, "gpg-agent.conf");
    if (!File.Exists(configPath)) {
      return null;
    }

    var lines = await File.ReadAllLinesAsync(configPath, ct).ConfigureAwait(false);
    var line = lines.FirstOrDefault(IsPinentryLine);
    return line is null ? null : ExtractPinentryPath(line);
  }

  public static async Task<bool> ConfigurePinentryAsync(string homeDirectory, string executablePath,
    bool restartAgent, bool overwriteExisting, CancellationToken ct) {
    Directory.CreateDirectory(homeDirectory);
    var configPath = Path.Combine(homeDirectory, "gpg-agent.conf");
    var existingLines = File.Exists(configPath)
      ? await File.ReadAllLinesAsync(configPath, ct).ConfigureAwait(false)
      : [];

    var newLine = FormatPinentryLine(executablePath);
    var currentPinentryLines = existingLines.Where(IsPinentryLine).ToArray();
    var targetPath = Path.GetFullPath(executablePath);

    if (currentPinentryLines.Length == 1 &&
        string.Equals(ExtractPinentryPath(currentPinentryLines[0]), targetPath, StringComparison.OrdinalIgnoreCase)) {
      return false;
    }

    if (currentPinentryLines.Length > 0 &&
        !overwriteExisting &&
        currentPinentryLines.Any(line => !IsPinentryForWindowsPath(ExtractPinentryPath(line)))) {
      return false;
    }

    var updated = existingLines
      .Where(static line => !IsPinentryLine(line) && !line.StartsWith(PREVIOUS_PREFIX, StringComparison.Ordinal))
      .ToList();

    var recordedPrevious = existingLines
      .FirstOrDefault(static line => line.StartsWith(PREVIOUS_PREFIX, StringComparison.Ordinal));
    if (recordedPrevious is not null) {
      updated.Add(recordedPrevious);
    }
    else if (currentPinentryLines.Length > 0 &&
             !IsPinentryForWindowsPath(ExtractPinentryPath(currentPinentryLines[0]))) {
      updated.Add(PREVIOUS_PREFIX + currentPinentryLines[0].Trim());
    }

    updated.Add(newLine);
    BackupIfExists(configPath);
    await File.WriteAllLinesAsync(configPath, updated, Utf8NoBom, ct).ConfigureAwait(false);

    if (restartAgent) {
      await RestartAgentAsync(ct).ConfigureAwait(false);
    }

    return true;
  }

  public static async Task<bool> UnconfigurePinentryAsync(string homeDirectory, string executablePath,
    bool restorePrevious, bool restartAgent, CancellationToken ct) {
    var configPath = Path.Combine(homeDirectory, "gpg-agent.conf");
    if (!File.Exists(configPath)) {
      return false;
    }

    var lines = await File.ReadAllLinesAsync(configPath, ct).ConfigureAwait(false);
    var pinentryLines = lines.Where(IsPinentryLine).ToArray();
    var targetPath = Path.GetFullPath(executablePath);
    if (pinentryLines.Length == 0 ||
        !pinentryLines.All(line =>
          string.Equals(ExtractPinentryPath(line), targetPath, StringComparison.OrdinalIgnoreCase) ||
          IsPinentryForWindowsPath(ExtractPinentryPath(line)))) {
      return false;
    }

    var previousLine = lines
      .FirstOrDefault(static line => line.StartsWith(PREVIOUS_PREFIX, StringComparison.Ordinal));
    var previous = previousLine?[PREVIOUS_PREFIX.Length..]?.Trim();

    var updated = lines
      .Where(static line => !IsPinentryLine(line) && !line.StartsWith(PREVIOUS_PREFIX, StringComparison.Ordinal))
      .ToList();
    if (restorePrevious &&
        !string.IsNullOrWhiteSpace(previous) &&
        IsPinentryLine(previous)) {
      updated.Add(previous);
    }

    BackupIfExists(configPath);
    await File.WriteAllLinesAsync(configPath, updated, Utf8NoBom, ct).ConfigureAwait(false);

    if (restartAgent) {
      await RestartAgentAsync(ct).ConfigureAwait(false);
    }

    return true;
  }

  private static async Task RestartAgentAsync(CancellationToken ct)
    => _ = await InvokeGpgConfAsync(ct, "--kill", "gpg-agent").ConfigureAwait(false);

  private static async Task<string?> TryResolveDirAsync(string dirName, CancellationToken ct) {
    var output = await InvokeGpgConfAsync(ct, "--list-dirs", dirName).ConfigureAwait(false);
    if (string.IsNullOrWhiteSpace(output)) {
      return null;
    }

    return NormalizeGpgPath(output);
  }

  private static string NormalizeGpgPath(string raw) {
    var trimmed = raw.Trim();
    if (trimmed.Length >= 4 &&
        char.IsAsciiLetter(trimmed[0]) &&
        trimmed.AsSpan(1, 3).Equals("%3a", StringComparison.OrdinalIgnoreCase)) {
      trimmed = $"{trimmed[0]}:{trimmed[4..]}";
    }

    return Uri.UnescapeDataString(trimmed).Replace('/', Path.DirectorySeparatorChar);
  }

  private static bool IsPinentryLine(string line)
    => line.TrimStart().StartsWith("pinentry-program ", StringComparison.OrdinalIgnoreCase);

  private static string ExtractPinentryPath(string line) {
    var value = line.Trim().Split(' ', 2)[1].Trim().Trim('"', '\'');
    return Path.GetFullPath(NormalizeGpgPath(value));
  }

  private static bool IsPinentryForWindowsPath(string path) {
    var name = Path.GetFileName(path);
    return string.Equals(name, "pfw.exe", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(name, "pfw-windows-x86_64.exe", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(name, "pfw-windows-aarch64.exe", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(name, "pfw.x64.exe", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(name, "pfw.arm64.exe", StringComparison.OrdinalIgnoreCase);
  }

  private static void BackupIfExists(string configPath) {
    if (!File.Exists(configPath)) {
      return;
    }

    var timestamp = DateTime.UtcNow.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture);
    File.Copy(configPath, $"{configPath}.pinentry-for-windows.{timestamp}.bak", true);
  }

  private static async Task<string?> InvokeGpgConfAsync(CancellationToken ct, params string[] arguments) {
    var start = new ProcessStartInfo("gpgconf") {
      UseShellExecute = false,
      CreateNoWindow = true,
      RedirectStandardOutput = true,
      RedirectStandardError = true
    };
    foreach (var argument in arguments) start.ArgumentList.Add(argument);

    Process? started;
    try {
      lock (ChildProcessGate.Sync) { started = Process.Start(start); }
    }
    catch (Exception error) when (error is IOException or Win32Exception) {
      return null;
    }

    using var process = started;
    if (process is null) {
      return null;
    }

    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
    deadline.CancelAfter(CommandTimeout);
    try {
      var stdout = process.StandardOutput.ReadToEndAsync(deadline.Token);
      var stderr = process.StandardError.ReadToEndAsync(deadline.Token);
      await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
      await stderr.ConfigureAwait(false);
      var output = await stdout.ConfigureAwait(false);
      return process.ExitCode == 0 ? output : null;
    }
    catch (OperationCanceledException) when (!ct.IsCancellationRequested) {
      if (!process.HasExited) {
        process.Kill(true);
      }

      return null;
    }
  }
}
