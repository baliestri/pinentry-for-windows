// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Cli.Terminal;
using Spectre.Console;
using static PinentryForWindows.Cli.Terminal.CliTheme;

namespace PinentryForWindows.Windows.Commands;

internal sealed class ConfigureCommand : ICliCommand {
  public string Name => "configure";
  public string Summary => "Guided setup or teardown for Windows GnuPG and WSL2 bridge";
  public CommandGroup Group => CommandGroup.Core;

  public void WriteHelp(IAnsiConsole console) {
    console.MarkupLine($"[{ACCENT}]Usage:[/] [{COMMAND}]pfw configure[/] [{ARGUMENT}][[OPTIONS]][/]");
    console.WriteLine();
    CliOutput.WriteList(console, "Options:", [
      ($"[{COMMAND}]--gpg[/]", "Configure Windows gpg-agent.conf"),
      ($"[{COMMAND}]--bridge[/]", "Configure the WSL2 broker and optional pairing"),
      ($"[{COMMAND}]--print-only[/]", "Print the pinentry-program line without editing files"),
      ($"[{COMMAND}]--undo[/]", "Restore/remove gpg-agent.conf (with --clear-cache / --reset-broker)"),
      ($"[{COMMAND}]--distro[/] [{ARGUMENT}]<NAME>[/]", "WSL distribution name when pairing"),
      ($"[{COMMAND}]--relay-cert[/] [{ARGUMENT}]<PATH>[/]", "Path to the WSL relay client.cer"),
      ($"[{COMMAND}]--enable-gpg-agent[/]", "Approve and enable S.gpg-agent.extra forwarding"),
      ($"[{COMMAND}]--enable-ssh-agent[/]", "Approve and enable use of the Windows SSH keys"),
      ($"[{COMMAND}]--autostart[/]", "Enable HKCU sign-in autostart for the broker"),
      ($"[{COMMAND}]--start[/]", "Start the background broker immediately"),
      ($"[{COMMAND}]--no-restart-agent[/]", "Skip restarting gpg-agent"),
      ($"[{COMMAND}]-y, --yes[/]", "Confirm prompts automatically")
    ]);
  }

  public Task<int> RunAsync(string[] args, CancellationToken ct) => ConfigureWorkflow.RunAsync(args, ct);
}
