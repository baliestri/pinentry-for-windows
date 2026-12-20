// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Cli.Commands;

/// <summary>Handles names no registered command claims, such as installed modules.</summary>
public interface ICommandFallback {
  /// <summary>Rows for help: the name and a one-line summary of each command it can run.</summary>
  IReadOnlyList<(string Name, string Summary)> ListCommands();

  /// <summary>Runs <paramref name="name" /> and returns its exit code, or null when it does not know the name.</summary>
  Task<int?> TryRunAsync(string name, string[] args, CancellationToken ct);
}
