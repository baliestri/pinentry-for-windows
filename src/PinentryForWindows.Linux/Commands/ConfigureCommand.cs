// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Runtime.Versioning;
using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Cli.Terminal;
using Spectre.Console;
using static PinentryForWindows.Cli.Terminal.CliTheme;

namespace PinentryForWindows.Linux.Commands;

[SupportedOSPlatform("linux")]
internal sealed class ConfigureCommand : ICliCommand {
  public string Name => "configure";
  public string Summary => "Guided setup or teardown for WSL2 pinentry and agent relay";
  public CommandGroup Group => CommandGroup.Core;

  public void WriteHelp(IAnsiConsole console) {
    console.MarkupLine($"[{ACCENT}]Usage:[/] [{COMMAND}]pfw configure[/] [{ARGUMENT}][[OPTIONS]][/]");
    console.WriteLine();
    CliOutput.WriteList(console, "Options:", [
      ($"[{COMMAND}]--dir[/] [{ARGUMENT}]<DIR>[/]", "Override the default relay directory"),
      ($"[{COMMAND}]--broker-cert[/] [{ARGUMENT}]<PATH>[/]",
        "Pin Windows broker.cer (--replace-broker to replace)"),
      ($"[{COMMAND}]--activate-pinentry[/]", "Configure WSL gpg-agent.conf pinentry-program"),
      ($"[{COMMAND}]--start-agent[/]", "Start the background S.gpg-agent.extra relay"),
      ($"[{COMMAND}]--agent-socket[/] [{ARGUMENT}]<PATH>[/]", "Override the agent Unix socket path"),
      ($"[{COMMAND}]--install-service[/]", "Install systemd --user pfw-agent-relay.service"),
      ($"[{COMMAND}]--ssh[/]", "Also expose the Windows SSH agent (with --start-agent or --install-service)"),
      ($"[{COMMAND}]--undo[/]", "Undo WSL configuration (add --revoked-on-windows to delete identity)"),
      ($"[{COMMAND}]-y, --yes[/]", "Confirm prompts automatically")
    ]);
  }

  public Task<int> RunAsync(string[] args, CancellationToken ct)
    => ConfigureWorkflow.RunAsync(args, RelayDirectory.Default, ct);
}
