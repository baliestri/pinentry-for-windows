// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Runtime.Versioning;
using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Cli.Terminal;
using PinentryForWindows.Contracts.Errors;
using Spectre.Console;
using static PinentryForWindows.Cli.Terminal.CliTheme;

namespace PinentryForWindows.Linux.Commands;

[SupportedOSPlatform("linux")]
internal sealed class DoctorCommand(ProductInfo product) : ICliCommand {
  public string Name => "doctor";
  public string Summary => "Check identity, permissions, and GnuPG";
  public CommandGroup Group => CommandGroup.Core;

  public void WriteHelp(IAnsiConsole console) {
    console.MarkupLine($"[{ACCENT}]Usage:[/] [{COMMAND}]pfw doctor[/] [{ARGUMENT}][[OPTIONS]][/]");
    console.WriteLine();
    CliOutput.WriteList(console, "Options:", [
      ($"[{COMMAND}]--fix[/]", "Attempt to repair fixable issues"),
      ($"[{COMMAND}]-y, --yes[/]", "Confirm all prompts automatically"),
      ($"[{COMMAND}]--dir[/] [{ARGUMENT}]<DIR>[/]", "Override the default relay directory")
    ]);
  }

  public async Task<int> RunAsync(string[] args, CancellationToken ct) {
    var fix = false;
    var assumeYes = false;
    var relayDir = RelayDirectory.Default;
    for (var i = 0; i < args.Length; i++)
      switch (args[i]) {
        case "--fix": fix = true; break;
        case "--yes":
        case "-y": assumeYes = true; break;
        case "--dir" when i + 1 < args.Length: relayDir = args[++i]; break;
        default:
          ErrorReporter.Report(ErrorCode.InvalidOption, fix: "pfw doctor --help");
          return 2;
      }

    return await RelayDiagnostics.CreateRegistry(product, relayDir).RunAsync(fix, assumeYes, ct).ConfigureAwait(false);
  }
}
