// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using Spectre.Console;

namespace PinentryForWindows.Cli.Commands;

/// <summary>One top-level command. Instances are registered explicitly; nothing is discovered by reflection.</summary>
public interface ICliCommand {
  string Name { get; }
  string Summary { get; }
  CommandGroup Group { get; }

  void WriteHelp(IAnsiConsole console);

  /// <summary>Runs with the arguments after the command name. Returns the process exit code.</summary>
  Task<int> RunAsync(string[] args, CancellationToken ct);
}
