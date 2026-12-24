// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Runtime.Versioning;
using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Cli.Terminal;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Linux.Security;
using Spectre.Console;
using static PinentryForWindows.Cli.Terminal.CliTheme;

namespace PinentryForWindows.Linux.Commands;

[SupportedOSPlatform("linux")]
internal sealed class IdentityCommand : ICliCommand {
  public string Name => "identity";
  public string Summary => "Manage the Linux TLS client identity and broker pin";
  public CommandGroup Group => CommandGroup.Platform;

  public void WriteHelp(IAnsiConsole console) {
    console.MarkupLine(
      $"[{ACCENT}]Usage:[/] [{COMMAND}]pfw identity[/] [{ARGUMENT}]<SUBCOMMAND>[/] [{ARGUMENT}][[OPTIONS]][/]");
    console.WriteLine();
    CliOutput.WriteList(console, "Subcommands:", [
      ($"[{COMMAND}]init[/] [{ARGUMENT}][[<DIR>]][/]", "Create the Linux relay private key and client.cer"),
      ($"[{COMMAND}]renew[/] [{ARGUMENT}][[<DIR>]][/]", "Renew client key and certificate, keeping the broker pin"),
      ($"[{COMMAND}]trust-broker[/] [{ARGUMENT}]<CERT>[/] [{COMMAND}]--replace[/]",
        "Pin or replace Windows broker.cer (--dir <DIR>)"),
      ($"[{COMMAND}]remove[/] [{ARGUMENT}][[<DIR>]][/]", "Remove the local client identity and pinned broker")
    ]);
  }

  public Task<int> RunAsync(string[] args, CancellationToken ct)
    => Task.FromResult(Run(args));

  private static int Run(string[] args) {
    if (!RelayDirectory.TryExtract(args, out var relayDir, out var positional)) {
      ErrorReporter.Report(ErrorCode.InvalidOption, "--dir needs a directory", "pfw identity --help");
      return 2;
    }

    switch (positional) {
      case ["init"]:
      case ["init", var _]:
      {
        var dir = positional.Length == 2 ? positional[1] : relayDir;
        var identity = new RelayIdentity(dir);
        identity.Create();
        Console.WriteLine($"Relay public certificate: {identity.PublicCertificatePath}");
        return 0;
      }
      case ["renew"]:
      case ["renew", var _]:
      {
        var dir = positional.Length == 2 ? positional[1] : relayDir;
        var identity = new RelayIdentity(dir);
        identity.Renew();
        Console.WriteLine($"Relay certificate renewed: {identity.PublicCertificatePath}");
        Console.WriteLine("Pair it on Windows with pfw client replace before the next use.");
        return 0;
      }
      case ["trust-broker", var certPath]:
        new RelayIdentity(relayDir).TrustBroker(certPath);
        Console.WriteLine("Broker identity pinned.");
        return 0;
      case ["trust-broker", var certPath, "--replace"]:
        new RelayIdentity(relayDir).TrustBroker(certPath, true);
        Console.WriteLine("Broker identity replaced.");
        return 0;
      case ["remove"]:
      case ["remove", var _]:
      {
        var dir = positional.Length == 2 ? positional[1] : relayDir;
        new RelayIdentity(dir).Remove();
        Console.WriteLine("Relay identity removed.");
        return 0;
      }
      default:
        ErrorReporter.Report(positional is ["init" or "renew" or "trust-broker" or "remove", ..]
          ? ErrorCode.InvalidOption
          : ErrorCode.UnknownCommand, fix: "pfw identity --help");
        return 2;
    }
  }
}
