// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Runtime.Versioning;
using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Cli.Terminal;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Linux.Relay;
using PinentryForWindows.Linux.Security;
using Spectre.Console;
using static PinentryForWindows.Cli.Terminal.CliTheme;

namespace PinentryForWindows.Linux.Commands;

[SupportedOSPlatform("linux")]
internal sealed class AgentCommand : ICliCommand {
  public string Name => "agent";
  public string Summary => "Expose the Windows gpg-agent and SSH agent on 0600 Unix sockets";
  public CommandGroup Group => CommandGroup.Platform;

  public void WriteHelp(IAnsiConsole console) {
    console.MarkupLine(
      $"[{ACCENT}]Usage:[/] [{COMMAND}]pfw agent[/] [{ARGUMENT}]<SUBCOMMAND>[/] [{ARGUMENT}][[OPTIONS]][/]");
    console.WriteLine();
    CliOutput.WriteList(console, "Subcommands:", [
      ($"[{COMMAND}]run[/] [{ARGUMENT}][[<SOCKET>]][/]",
        "Run the S.gpg-agent.extra Unix socket relay in the foreground"),
      ($"[{COMMAND}]start[/] [{ARGUMENT}][[<SOCKET>]][/]", "Start the agent socket relay in the background"),
      ($"[{COMMAND}]stop[/]", "Stop the background agent relay cleanly (SIGTERM)"),
      ($"[{COMMAND}]status[/]", "Check if the background agent relay is running"),
      ($"[{COMMAND}]service install[/] [{ARGUMENT}][[<SOCKET>]][/]",
        "Install systemd --user unit pfw-agent-relay.service"),
      ($"[{COMMAND}]service uninstall[/]", "Disable and remove pfw-agent-relay.service")
    ]);
    CliOutput.WriteList(console, "Options:", [
      ($"[{COMMAND}]--ssh[/]", "Also serve the Windows SSH agent on S.ssh-agent (run, start, service install)"),
      ($"[{COMMAND}]--dir[/] [{ARGUMENT}]<DIR>[/]", "Override the default relay directory")
    ]);
  }

  public async Task<int> RunAsync(string[] args, CancellationToken ct) {
    if (!RelayDirectory.TryExtract(args, out var relayDir, out var positional)) {
      ErrorReporter.Report(ErrorCode.InvalidOption, "--dir needs a directory", "pfw agent --help");
      return 2;
    }

    var ssh = positional is ["run" or "start", ..] or ["service", "install", ..] &&
              positional.Contains("--ssh", StringComparer.Ordinal);
    if (ssh) {
      positional = positional.Where(static value => !string.Equals(value, "--ssh", StringComparison.Ordinal)).ToArray();
    }

    switch (positional) {
      case var _ when positional.Any(static value => value.StartsWith("--", StringComparison.Ordinal)):
        ErrorReporter.Report(ErrorCode.InvalidOption, fix: "pfw agent --help");
        return 2;
      case ["run"]:
      case ["run", var _]:
      {
        var socket = positional.Length == 2 ? positional[1] : AgentServiceManager.DefaultSocketPath();
        await AgentServiceManager.RunAsync(new RelayIdentity(relayDir), relayDir, socket, ssh, ct)
          .ConfigureAwait(false);
        return 0;
      }
      case ["start"]:
      case ["start", var _]:
      {
        var socket = positional.Length == 2 ? positional[1] : AgentServiceManager.DefaultSocketPath();
        return await AgentServiceManager.StartAsync(new RelayIdentity(relayDir), relayDir, socket, ssh, ct)
          .ConfigureAwait(false);
      }
      case ["stop"]:
        return await AgentServiceManager.StopAsync(relayDir, ct).ConfigureAwait(false);
      case ["status"]:
        return AgentServiceManager.Status(relayDir);
      case ["service", "install"]:
      case ["service", "install", var _]:
      {
        var socket = positional.Length == 3 ? positional[2] : AgentServiceManager.DefaultSocketPath();
        return await AgentServiceManager.InstallSystemdServiceAsync(relayDir, socket, ssh, ct)
          .ConfigureAwait(false);
      }
      case ["service", "uninstall"]:
        return await AgentServiceManager.UninstallSystemdServiceAsync(ct).ConfigureAwait(false);
      default:
        ErrorReporter.Report(positional is ["run" or "start" or "stop" or "status" or "service", ..]
          ? ErrorCode.InvalidOption
          : ErrorCode.UnknownCommand, fix: "pfw agent --help");
        return 2;
    }
  }
}
