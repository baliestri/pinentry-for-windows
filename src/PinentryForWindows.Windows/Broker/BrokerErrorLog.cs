// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Globalization;
using System.Text;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Errors;

namespace PinentryForWindows.Windows.Broker;

/// <summary>
///   Errors of the hidden background broker. Each line holds only the UTC time, the code and its fixed title; origins,
///   paths, descriptions, grips and certificates never reach this file. Logging is best-effort.
/// </summary>
internal sealed class BrokerErrorLog(string brokerDirectory, long maxBytes = 256 * 1024) {
  private const string TIME_FORMAT = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";
  private readonly Lock _sync = new();
  private string CurrentPath => Path.Combine(brokerDirectory, "broker.log");
  private string PreviousPath => CurrentPath + ".1";

  public void Write(ErrorCode code) {
    var line =
      $"{DateTime.UtcNow.ToString(TIME_FORMAT, CultureInfo.InvariantCulture)} {PfwErrorReporter.CodeText(code)} {ErrorCatalog.Get(code).Title}\n";
    lock (_sync) {
      try {
        Directory.CreateDirectory(brokerDirectory);
        if (File.Exists(CurrentPath) &&
            new FileInfo(CurrentPath).Length + line.Length > maxBytes) {
          File.Move(CurrentPath, PreviousPath, true);
        }

        File.AppendAllText(CurrentPath, line, Encoding.ASCII);
      }
      catch (Exception error) when (error is IOException or UnauthorizedAccessException) {
        // A log that cannot be written must not stop the broker.
      }
    }
  }

  /// <summary>Most recent recorded error, or <see langword="null" /> when there is none.</summary>
  public (DateTime TimeUtc, ErrorCode Code)? ReadLast() {
    try {
      foreach (var path in new[] { CurrentPath, PreviousPath }) {
        if (!File.Exists(path)) {
          continue;
        }

        foreach (var line in File.ReadAllLines(path, Encoding.ASCII).Reverse())
          if (TryParse(line, out var entry)) {
            return entry;
          }
      }
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException) {
      // Unreadable is the same as empty for diagnostics.
    }

    return null;
  }

  public void Delete() {
    // File.Delete tolerates a missing file, but not a missing directory.
    if (Directory.Exists(brokerDirectory)) {
      File.Delete(CurrentPath);
      File.Delete(PreviousPath);
    }
  }

  private static bool TryParse(string line, out (DateTime TimeUtc, ErrorCode Code) entry) {
    entry = default;
    var parts = line.Split(' ', 3);
    if (parts.Length != 3 ||
        !parts[1].StartsWith("PFW", StringComparison.Ordinal) ||
        !DateTime.TryParseExact(parts[0], TIME_FORMAT, CultureInfo.InvariantCulture,
          DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var time) ||
        !int.TryParse(parts[1].AsSpan(3), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ||
        !Enum.IsDefined((ErrorCode)number)) {
      return false;
    }

    entry = (time, (ErrorCode)number);
    return true;
  }
}
