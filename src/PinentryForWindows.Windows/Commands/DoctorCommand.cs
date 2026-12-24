// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Cli.Terminal;
using PinentryForWindows.Contracts.Errors;
using Spectre.Console;
using static PinentryForWindows.Cli.Terminal.CliTheme;

namespace PinentryForWindows.Windows.Commands;

internal sealed class DoctorCommand(ProductInfo product) : ICliCommand {
  public string Name => "doctor";
  public string Summary => "Check prerequisites, GnuPG, cache, and WSL2 bridge";
  public CommandGroup Group => CommandGroup.Core;

  public void WriteHelp(IAnsiConsole console) {
    console.MarkupLine($"[{ACCENT}]Usage:[/] [{COMMAND}]pfw doctor[/] [{ARGUMENT}][[OPTIONS]][/]");
    console.WriteLine();
    CliOutput.WriteList(console, "Options:", [
      ($"[{COMMAND}]--fix[/]", "Attempt to repair fixable issues"),
      ($"[{COMMAND}]-y, --yes[/]", "Confirm all prompts automatically")
    ]);
  }

  public async Task<int> RunAsync(string[] args, CancellationToken ct) {
    var fix = false;
    var assumeYes = false;
    foreach (var arg in args)
      switch (arg) {
        case "--fix": fix = true; break;
        case "--yes":
        case "-y": assumeYes = true; break;
        default:
          ErrorReporter.Report(ErrorCode.InvalidOption, fix: "pfw doctor --help");
          return 2;
      }

    return await PinentryDiagnostics.CreateRegistry(product).RunAsync(fix, assumeYes, ct).ConfigureAwait(false);
  }
}
