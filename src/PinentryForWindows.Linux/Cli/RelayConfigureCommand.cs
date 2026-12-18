// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Globalization;
using System.Runtime.Versioning;
using System.Text;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Errors;
using PinentryForWindows.Linux.Relay;
using PinentryForWindows.Linux.Security;
using Spectre.Console;
using static PinentryForWindows.Cli.CliTheme;

namespace PinentryForWindows.Linux.Cli;

[SupportedOSPlatform("linux")]
internal static class RelayConfigureCommand {
  private readonly static UTF8Encoding Utf8NoBom = new(false);

  public static async Task<int> RunAsync(string[] args, string defaultRelayDir, CancellationToken ct) {
    if (!TryParseOptions(args, defaultRelayDir, out var options)) {
      PfwErrorReporter.Report(ErrorCode.InvalidOption, fix: "pfw-relay configure --help");
      return 2;
    }

    if (options.Undo) {
      return await RunUndoAsync(options, ct).ConfigureAwait(false);
    }

    var identity = new RelayIdentity(options.RelayDirectory);
    if (!File.Exists(identity.PrivateKeyPath)) {
      identity.Create();
      AnsiConsole.MarkupLine($"[green]Created relay identity:[/] {Markup.Escape(identity.PublicCertificatePath)}");
    }
    else {
      AnsiConsole.MarkupLine($"[dim]Relay identity already exists:[/] {Markup.Escape(identity.PublicCertificatePath)}");
    }

    if (!string.IsNullOrWhiteSpace(options.BrokerCertificatePath)) {
      identity.TrustBroker(options.BrokerCertificatePath, options.ReplaceBroker);
      AnsiConsole.MarkupLine("[green]Broker certificate pinned.[/]");
    }
    else if (!File.Exists(Path.Combine(options.RelayDirectory, "broker.cer"))) {
      AnsiConsole.Write(new Panel(
        $"Pair this public certificate on Windows:\n  [bold]{Markup.Escape(identity.PublicCertificatePath)}[/]\n" +
        "Then pin Windows broker.cer with:\n" +
        $"  [{COMMAND}]pfw-relay identity trust-broker /mnt/c/path/to/broker.cer[/]") {
        Header = new PanelHeader("[yellow]Next step: pair with Windows[/]"),
        Border = BoxBorder.Rounded
      });
    }

    var activatePinentry = options.ActivatePinentry ||
                           File.Exists(Path.Combine(options.RelayDirectory, "broker.cer")) &&
                           RelayCliConsole.IsInteractive &&
                           RelayCliConsole.Confirm("Configure WSL gpg-agent.conf to use pfw-relay as pinentry-program?",
                             true, options.AssumeYes);
    if (activatePinentry) {
      var homeDir = await RelayDoctorCommand.TryResolveGpgHomeAsync(ct).ConfigureAwait(false) ??
                    throw new CodedException(ErrorCode.GpgConfNotFound);
      await RelayDoctorCommand.ConfigureLinuxPinentryAsync(homeDir, RelayExecutable.Path, ct).ConfigureAwait(false);
      AnsiConsole.MarkupLine("[green]Configured WSL gpg-agent.conf.[/]");
    }

    if (options.InstallService) {
      var socketPath = options.AgentSocketPath ?? AgentServiceManager.DefaultSocketPath();
      _ = await AgentServiceManager.InstallSystemdServiceAsync(options.RelayDirectory, socketPath, options.Ssh, ct)
        .ConfigureAwait(false);
    }
    else if (options.StartAgent) {
      var socketPath = options.AgentSocketPath ?? AgentServiceManager.DefaultSocketPath();
      return await AgentServiceManager.StartAsync(identity, options.RelayDirectory, socketPath, options.Ssh, ct)
        .ConfigureAwait(false);
    }

    return 0;
  }

  private static async Task<int> RunUndoAsync(ConfigureOptions options, CancellationToken ct) {
    var homeDir = await RelayDoctorCommand.TryResolveGpgHomeAsync(ct).ConfigureAwait(false);
    // Earlier releases recorded the process path even when the relay is started through a wrapper.
    string[] executables = [
      .. new[] { RelayExecutable.TryGetPath(), Environment.ProcessPath }.OfType<string>()
    ];
    if (homeDir is not null) {
      var configPath = Path.Combine(homeDir, "gpg-agent.conf");
      if (File.Exists(configPath)) {
        var lines = await File.ReadAllLinesAsync(configPath, ct).ConfigureAwait(false);
        var updated = lines.Where(line =>
          !line.TrimStart().StartsWith("pinentry-program ", StringComparison.OrdinalIgnoreCase) ||
          !executables.Any(executable => line.Contains(executable, StringComparison.Ordinal))).ToArray();
        if (updated.Length != lines.Length) {
          var timestamp = DateTime.UtcNow.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture);
          File.Copy(configPath, $"{configPath}.pfw-backup.{timestamp}", true);
          await File.WriteAllLinesAsync(configPath, updated, Utf8NoBom, ct).ConfigureAwait(false);
          File.SetUnixFileMode(configPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
          await RelayDoctorCommand.KillLinuxGpgAgentAsync(ct).ConfigureAwait(false);
          AnsiConsole.MarkupLine("[green]Removed pfw-relay from WSL gpg-agent.conf.[/]");
        }
      }
    }

    _ = await AgentServiceManager.StopAsync(options.RelayDirectory, ct).ConfigureAwait(false);
    if (AgentServiceManager.SystemdUnitExists()) {
      _ = await AgentServiceManager.UninstallSystemdServiceAsync(ct).ConfigureAwait(false);
    }

    if (options.RevokedOnWindows) {
      new RelayIdentity(options.RelayDirectory).Remove();
      AnsiConsole.MarkupLine("[green]Removed local relay identity.[/]");
    }
    else {
      AnsiConsole.MarkupLine(
        "[yellow]Relay identity preserved until revoked on Windows. Re-run with --undo --revoked-on-windows after revoking.[/]");
    }

    return 0;
  }

  private static bool TryParseOptions(string[] args, string defaultRelayDir, out ConfigureOptions options) {
    options = new ConfigureOptions(defaultRelayDir);
    for (var i = 0; i < args.Length; i++)
      switch (args[i]) {
        case "--undo": options = options with { Undo = true }; break;
        case "--activate-pinentry": options = options with { ActivatePinentry = true }; break;
        case "--replace-broker": options = options with { ReplaceBroker = true }; break;
        case "--install-service": options = options with { InstallService = true }; break;
        case "--start-agent": options = options with { StartAgent = true }; break;
        case "--ssh": options = options with { Ssh = true }; break;
        case "--revoked-on-windows": options = options with { RevokedOnWindows = true }; break;
        case "--yes":
        case "-y": options = options with { AssumeYes = true }; break;
        case "--dir":
          if (i + 1 >= args.Length) {
            return false;
          }

          options = options with { RelayDirectory = args[++i] };
          break;
        case "--broker-cert":
          if (i + 1 >= args.Length) {
            return false;
          }

          options = options with { BrokerCertificatePath = args[++i] };
          break;
        case "--agent-socket":
          if (i + 1 >= args.Length) {
            return false;
          }

          options = options with { AgentSocketPath = args[++i], StartAgent = true };
          break;
        default:
          return false;
      }

    return !options.Ssh || options.StartAgent || options.InstallService;
  }

  private sealed record ConfigureOptions(
    string RelayDirectory,
    bool Undo = false,
    bool ActivatePinentry = false,
    bool ReplaceBroker = false,
    bool InstallService = false,
    bool StartAgent = false,
    bool Ssh = false,
    bool RevokedOnWindows = false,
    bool AssumeYes = false,
    string? BrokerCertificatePath = null,
    string? AgentSocketPath = null
  );
}
