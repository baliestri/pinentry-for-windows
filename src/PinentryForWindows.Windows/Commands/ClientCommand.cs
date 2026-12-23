// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Globalization;
using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Cli.Terminal;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Windows.Broker;
using Spectre.Console;
using static PinentryForWindows.Cli.Terminal.CliTheme;

namespace PinentryForWindows.Windows.Commands;

internal sealed class ClientCommand : ICliCommand {
  public string Name => "client";
  public string Summary => "Manage paired WSL2 clients and the protocols granted to them";
  public CommandGroup Group => CommandGroup.Platform;

  public void WriteHelp(IAnsiConsole console) {
    console.MarkupLine(
      $"[{ACCENT}]Usage:[/] [{COMMAND}]pfw client[/] [{ARGUMENT}]<SUBCOMMAND>[/] [{ARGUMENT}][[OPTIONS]][/]");
    console.WriteLine();
    CliOutput.WriteList(console, "Subcommands:", [
      ($"[{COMMAND}]list[/]", "List paired clients with expiry and grants"),
      ($"[{COMMAND}]approve[/] [{ARGUMENT}]<CERT> <ORIGIN>[/]", "Pair a WSL2 client certificate (e.g. wsl:archlinux)"),
      ($"[{COMMAND}]replace[/] [{ARGUMENT}]<CERT> <ORIGIN>[/]",
        "Pair a renewed certificate and remove the old pairing of the same origin"),
      ($"[{COMMAND}]remove[/] [{ARGUMENT}]<CLIENT>[/]", "Remove a pairing and its grants"),
      ($"[{COMMAND}]grant[/] [{ARGUMENT}]<CLIENT> <PROTOCOL>[/]", "Let a client use a module protocol"),
      ($"[{COMMAND}]revoke[/] [{ARGUMENT}]<CLIENT> <PROTOCOL>[/]", "Take a module protocol away from a client")
    ]);
    CliOutput.WriteList(console, "Arguments:", [
      ($"[{ARGUMENT}]<CLIENT>[/]", "A client.cer file, an origin such as wsl:archlinux, or 8+ fingerprint digits"),
      ($"[{ARGUMENT}]<PROTOCOL>[/]", "A protocol such as pfw-ssh-agent/1")
    ]);
    CliOutput.WriteList(console, "Options:", [
      ($"[{COMMAND}]--broker-dir[/] [{ARGUMENT}]<DIR>[/]", "Override the default broker directory"),
      ($"[{COMMAND}]-y, --yes[/]", "Remove without asking")
    ]);
  }

  public Task<int> RunAsync(string[] args, CancellationToken ct)
    => Task.FromResult(Run(args));

  private static int Run(string[] args) {
    if (!TryExtractOptions(args, out var brokerDir, out var assumeYes, out var positional)) {
      ErrorReporter.Report(ErrorCode.InvalidOption, "--broker-dir needs a directory", "pfw client --help");
      return 2;
    }

    var identity = new BrokerIdentity(brokerDir);
    var registry = identity.Clients;
    registry.MigrateLegacyApprovals();
    switch (positional) {
      case ["list"]:
        WriteList(registry.List());
        return 0;
      case ["approve", var certPath, var origin]:
        identity.ApproveClient(certPath, origin);
        Console.WriteLine("Client paired.");
        return 0;
      case ["replace", var certPath, var origin]:
        identity.ReplaceClient(certPath, origin);
        Console.WriteLine("Client pairing replaced; its grants were removed.");
        return 0;
      case ["remove", var selector]:
        return Remove(registry, registry.Resolve(selector), assumeYes);
      case ["grant", var selector, var alpn]:
        registry.Grant(registry.Resolve(selector), alpn);
        Console.WriteLine($"Client may now use {alpn}.");
        return 0;
      case ["revoke", var selector, var alpn]:
        registry.Revoke(registry.Resolve(selector), alpn);
        Console.WriteLine($"Client may no longer use {alpn}.");
        return 0;
      default:
        ErrorReporter.Report(
          positional is ["list" or "approve" or "replace" or "remove" or "grant" or "revoke", ..]
            ? ErrorCode.InvalidOption
            : ErrorCode.UnknownCommand, fix: "pfw client --help");
        return 2;
    }
  }

  private static int Remove(ClientRegistry registry, PairedClient client, bool assumeYes) {
    var label = $"{client.Origin} ({client.Fingerprint[..12]})";
    if (!assumeYes &&
        !CliOutput.IsInteractive) {
      ErrorReporter.Report(ErrorCode.InvalidOption, "removing a pairing needs confirmation",
        "pass --yes to remove without a prompt");
      return 2;
    }

    if (!CliOutput.Confirm($"Remove the pairing of {label}?", false, assumeYes)) {
      Console.WriteLine("Nothing was removed.");
      return 1;
    }

    registry.Remove(client);
    Console.WriteLine($"Client {label} removed.");
    Console.WriteLine("Its cached passphrases stay encrypted and can no longer be used; " +
                      "'pfw cache clear' deletes every cached entry.");
    return 0;
  }

  private static void WriteList(IReadOnlyList<PairedClient> clients) {
    if (clients.Count == 0) {
      Console.WriteLine("No paired clients.");
      return;
    }

    foreach (var client in clients)
      Console.WriteLine(string.Join("  ", client.Origin, client.Fingerprint[..12],
        "valid until " + client.Expiry.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        client.Grants.Count == 0 ? "grants: none" : "grants: " + string.Join(", ", client.Grants)));
  }

  private static bool TryExtractOptions(string[] args, out string brokerDir, out bool assumeYes,
    out string[] positional) {
    brokerDir = BrokerProcessManager.DefaultBrokerDirectory;
    assumeYes = false;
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
      else if (args[i] is "--yes" or "-y") {
        assumeYes = true;
      }
      else {
        list.Add(args[i]);
      }

    positional = list.ToArray();
    return true;
  }
}
