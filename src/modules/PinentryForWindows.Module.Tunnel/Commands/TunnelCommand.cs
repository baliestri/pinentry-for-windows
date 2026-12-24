// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Cli.Terminal;
using PinentryForWindows.Contracts.Errors;
using Spectre.Console;
using static PinentryForWindows.Cli.Terminal.CliTheme;

namespace PinentryForWindows.Module.Tunnel.Commands;

/// <summary>One command of <c>pfw tunnel</c>. <paramref name="usage" /> is what follows the name in the help.</summary>
internal sealed class TunnelCommand(
  string name,
  string summary,
  string usage,
  Func<string[], CancellationToken, Task<int>> run,
  CommandGroup group = CommandGroup.Core
) : ICliCommand {
  public string Name => name;
  public string Summary => summary;
  public CommandGroup Group => group;

  public void WriteHelp(IAnsiConsole console) {
    console.MarkupLine($"[{ACCENT}]Usage:[/] [{COMMAND}]pfw tunnel {name}[/] [{ARGUMENT}]{Markup.Escape(usage)}[/]");
    console.WriteLine();
    console.MarkupLine(Markup.Escape(summary));
  }

  public Task<int> RunAsync(string[] args, CancellationToken ct)
    => run(args, ct);

  /// <summary>Reports wrong arguments without repeating them.</summary>
  public static int Misuse(string name) {
    ErrorReporter.Report(ErrorCode.InvalidOption, fix: $"pfw tunnel {name} --help");
    return 2;
  }
}
