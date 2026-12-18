// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Cli.Terminal;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Windows.Broker;
using Spectre.Console;
using static PinentryForWindows.Cli.Terminal.CliTheme;

namespace PinentryForWindows.Windows.Commands;

internal sealed class ClientCommand : ICliCommand {
  public string Name => "client";
  public string Summary => "Manage paired WSL2 client certificates and agent access";
  public CommandGroup Group => CommandGroup.Platform;

  public void WriteHelp(IAnsiConsole console) {
    console.MarkupLine(
      $"[{ACCENT}]Usage:[/] [{COMMAND}]pfw client[/] [{ARGUMENT}]<SUBCOMMAND>[/] [{ARGUMENT}][[OPTIONS]][/]");
    console.WriteLine();
    CliOutput.WriteList(console, "Subcommands:", [
      ($"[{COMMAND}]approve[/] [{ARGUMENT}]<CERT> <ORIGIN>[/]", "Pair a WSL2 client certificate (e.g. wsl:archlinux)"),
      ($"[{COMMAND}]replace[/] [{ARGUMENT}]<CERT> <ORIGIN>[/]",
        "Replace a renewed client certificate (drops agent and SSH approval)"),
      ($"[{COMMAND}]revoke[/] [{ARGUMENT}]<CERT>[/]", "Revoke a paired client certificate"),
      ($"[{COMMAND}]approve-agent[/] [{ARGUMENT}]<CERT>[/]",
        "Allow a paired client to reach Windows S.gpg-agent.extra"),
      ($"[{COMMAND}]revoke-agent[/] [{ARGUMENT}]<CERT>[/]", "Revoke S.gpg-agent.extra access while keeping pinentry"),
      ($"[{COMMAND}]approve-ssh[/] [{ARGUMENT}]<CERT>[/]", "Allow a paired client to use the Windows SSH keys"),
      ($"[{COMMAND}]revoke-ssh[/] [{ARGUMENT}]<CERT>[/]", "Revoke use of the Windows SSH keys while keeping pinentry")
    ]);
    CliOutput.WriteList(console, "Options:", [
      ($"[{COMMAND}]--broker-dir[/] [{ARGUMENT}]<DIR>[/]", "Override the default broker directory")
    ]);
  }

  public Task<int> RunAsync(string[] args, CancellationToken ct) => Task.FromResult(Run(args));

  private static int Run(string[] args) {
    if (!TryExtractOptionalBrokerDir(args, out var brokerDir, out var positional)) {
      ErrorReporter.Report(ErrorCode.InvalidOption, "--broker-dir needs a directory", "pfw client --help");
      return 2;
    }

    switch (positional) {
      case ["approve", var certPath, var origin]:
        new BrokerIdentity(brokerDir).ApproveClient(certPath, origin);
        Console.WriteLine("Client paired.");
        return 0;
      case ["replace", var certPath, var origin]:
        new BrokerIdentity(brokerDir).ReplaceClient(certPath, origin);
        Console.WriteLine("Client pairing replaced.");
        return 0;
      case ["revoke", var certPath]:
      {
        using var certificate = CertificateFile.Load(certPath);
        new BrokerIdentity(brokerDir).RevokeClient(certificate);
        Console.WriteLine("Client revoked.");
        return 0;
      }
      case ["approve-agent", var certPath]:
        new BrokerIdentity(brokerDir).ApproveAgentClient(certPath);
        Console.WriteLine("Client approved for gpg-agent-extra forwarding.");
        return 0;
      case ["revoke-agent", var certPath]:
      {
        using var certificate = CertificateFile.Load(certPath);
        new BrokerIdentity(brokerDir).RevokeAgentClient(certificate);
        Console.WriteLine("Client gpg-agent-extra access revoked.");
        return 0;
      }
      case ["approve-ssh", var certPath]:
        new BrokerIdentity(brokerDir).ApproveSshClient(certPath);
        Console.WriteLine("Client approved to use the Windows SSH keys.");
        return 0;
      case ["revoke-ssh", var certPath]:
      {
        using var certificate = CertificateFile.Load(certPath);
        new BrokerIdentity(brokerDir).RevokeSshClient(certificate);
        Console.WriteLine("Client access to the Windows SSH keys revoked.");
        return 0;
      }
      default:
        ErrorReporter.Report(
          positional is [
            "approve" or "replace" or "revoke" or "approve-agent" or "revoke-agent" or "approve-ssh"
            or "revoke-ssh",
            ..
          ]
            ? ErrorCode.InvalidOption
            : ErrorCode.UnknownCommand, fix: "pfw client --help");
        return 2;
    }
  }

  private static bool TryExtractOptionalBrokerDir(string[] args, out string brokerDir, out string[] positional) {
    brokerDir = BrokerProcessManager.DefaultBrokerDirectory;
    var list = new List<string>(args.Length);
    for (var i = 0; i < args.Length; i++)
      if (string.Equals(args[i], "--broker-dir", StringComparison.Ordinal)) {
        if (i + 1 >= args.Length ||
            string.IsNullOrWhiteSpace(args[i + 1])) {
          positional = [];
          return false;
        }

        brokerDir = args[++i];
      }
      else {
        list.Add(args[i]);
      }

    positional = list.ToArray();
    return true;
  }
}
