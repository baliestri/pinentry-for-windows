// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using Microsoft.Win32;
using PinentryForWindows.Cli.Terminal;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Contracts.Protocols;
using PinentryForWindows.Windows.Broker;
using PinentryForWindows.Windows.Cache;
using Spectre.Console;

namespace PinentryForWindows.Windows.Commands;

internal static class ConfigureWorkflow {
  public static async Task<int> RunAsync(string[] args, CancellationToken ct) {
    if (!TryParseOptions(args, out var options)) {
      ErrorReporter.Report(ErrorCode.InvalidOption, fix: "pfw configure --help");
      return 2;
    }

    var executable = Environment.ProcessPath ?? throw new CodedException(ErrorCode.ExecutablePathUnavailable);
    if (options.PrintOnly) {
      Console.WriteLine(GnuPgConfigManager.FormatPinentryLine(executable));
      return 0;
    }

    if (options.Undo) {
      return await RunUndoAsync(executable, options, ct).ConfigureAwait(false);
    }

    var configureGpg = options.Gpg || !options.Bridge;
    var configureBridge = options.Bridge;

    if (options is { Gpg: false, Bridge: false } &&
        CliOutput.IsInteractive) {
      configureGpg = CliOutput.Confirm("Configure Windows GnuPG (gpg-agent.conf) to use this pinentry?", true,
        options.AssumeYes);
      configureBridge = CliOutput.Confirm("Configure the WSL2 bridge (broker) as well?", false, options.AssumeYes);
    }

    if (configureGpg) {
      await ConfigureWindowsGnuPgAsync(executable, options, ct).ConfigureAwait(false);
    }

    if (configureBridge) {
      await ConfigureBridgeAsync(options, ct).ConfigureAwait(false);
    }

    return 0;
  }

  private static async Task ConfigureWindowsGnuPgAsync(string executable, ConfigureOptions options,
    CancellationToken ct) {
    var homeDir = await GnuPgConfigManager.TryResolveHomeDirectoryAsync(ct).ConfigureAwait(false) ??
                  throw new CodedException(ErrorCode.GpgConfNotFound);
    var existing = await GnuPgConfigManager.ReadConfiguredPinentryAsync(homeDir, ct).ConfigureAwait(false);
    var overwrite = options.AssumeYes;
    if (existing is not null &&
        !string.Equals(existing, Path.GetFullPath(executable), StringComparison.OrdinalIgnoreCase) &&
        !overwrite) {
      overwrite = CliOutput.Confirm($"Replace existing pinentry-program ({Markup.Escape(existing)})?", true, false);
    }

    var changed = await GnuPgConfigManager.ConfigurePinentryAsync(homeDir, executable, !options.NoRestartAgent,
      overwrite, ct).ConfigureAwait(false);
    AnsiConsole.MarkupLine(changed
      ? "[green]Configured Windows gpg-agent.conf.[/]"
      : "[dim]Windows gpg-agent.conf unchanged.[/]");
  }

  private static async Task ConfigureBridgeAsync(ConfigureOptions options, CancellationToken ct) {
    var brokerDir = options.BrokerDirectory ?? BrokerProcessManager.DefaultBrokerDirectory;
    var identity = new BrokerIdentity(brokerDir);
    using (identity.GetOrCreateServerCertificate()) { }

    AnsiConsole.MarkupLine($"[green]Broker identity ready:[/] {Markup.Escape(identity.PublicCertificatePath)}");

    if (!IsHyperVServiceRegistered()) {
      var regCommand =
        $"reg add \"HKLM\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Virtualization\\GuestCommunicationServices\\{HyperVEndpoint.ServiceId}\" " +
        "/v ElementName /t REG_SZ /d \"PinentryForWindows Broker\" /f";
      AnsiConsole.Write(new Panel(Markup.Escape(regCommand)) {
        Header = new PanelHeader("[yellow]Run once in an elevated Command Prompt[/]"),
        Border = BoxBorder.Rounded
      });
    }

    if (!string.IsNullOrWhiteSpace(options.RelayCertificatePath) &&
        !string.IsNullOrWhiteSpace(options.Distribution)) {
      identity.ApproveClient(options.RelayCertificatePath, $"wsl:{options.Distribution}");
      AnsiConsole.MarkupLine($"[green]Paired WSL client:[/] wsl:{Markup.Escape(options.Distribution)}");
      var clients = identity.Clients;
      if (options.EnableGpgAgent) {
        clients.Grant(clients.Resolve(options.RelayCertificatePath), KnownProtocols.GPG_AGENT_EXTRA);
        AnsiConsole.MarkupLine("[green]Approved S.gpg-agent.extra forwarding for client.[/]");
      }

      if (options.EnableSshAgent) {
        clients.Grant(clients.Resolve(options.RelayCertificatePath), KnownProtocols.SSH_AGENT);
        AnsiConsole.MarkupLine("[green]Approved use of the Windows SSH keys for client.[/]");
      }
    }

    var brokerOptions = new BrokerOptions(options.EnableGpgAgent, EnableSshAgent: options.EnableSshAgent);
    var enableAutostart = options.Autostart ||
                          CliOutput.IsInteractive &&
                          CliOutput.Confirm("Enable background broker autostart at Windows sign-in?", true,
                            options.AssumeYes);
    if (enableAutostart) {
      _ = BrokerProcessManager.EnableAutostart(brokerDir, brokerOptions);
    }

    var startNow = options.StartNow ||
                   CliOutput.IsInteractive &&
                   CliOutput.Confirm("Start the background broker now?", true, options.AssumeYes);
    if (startNow) {
      _ = await BrokerProcessManager.StartAsync(brokerDir, brokerOptions, ct).ConfigureAwait(false);
    }
  }

  private static async Task<int> RunUndoAsync(string executable, ConfigureOptions options, CancellationToken ct) {
    var homeDir = await GnuPgConfigManager.TryResolveHomeDirectoryAsync(ct).ConfigureAwait(false);
    if (homeDir is not null) {
      var restore = true;
      if (CliOutput.IsInteractive &&
          !options.AssumeYes) {
        var choice = AnsiConsole.Prompt(new SelectionPrompt<string>()
          .Title("How should Windows gpg-agent.conf be updated?")
          .AddChoices("Restore previous pinentry-program (if recorded)", "Remove pinentry-program line"));
        restore = choice.StartsWith("Restore", StringComparison.Ordinal);
      }

      var changed = await GnuPgConfigManager.UnconfigurePinentryAsync(homeDir, executable, restore,
        !options.NoRestartAgent, ct).ConfigureAwait(false);
      AnsiConsole.MarkupLine(changed
        ? "[green]Updated Windows gpg-agent.conf.[/]"
        : "[dim]No matching pinentry-program entry found in gpg-agent.conf.[/]");
    }

    var clearCache = options.ClearCache ||
                     CliOutput.IsInteractive &&
                     CliOutput.Confirm("Clear persistent Windows Hello cache?", false, options.AssumeYes);
    if (clearCache) {
      _ = await PinentryPaths.CreateCache().ClearAllAsync(ct).ConfigureAwait(false);
      AnsiConsole.MarkupLine("[green]Persistent cache cleared.[/]");
    }

    var brokerDir = options.BrokerDirectory ?? BrokerProcessManager.DefaultBrokerDirectory;
    var resetBroker = options.ResetBroker ||
                      CliOutput.IsInteractive &&
                      CliOutput.Confirm("Stop broker, disable autostart, and remove broker identity?", false,
                        options.AssumeYes);
    if (resetBroker) {
      _ = BrokerProcessManager.Stop(brokerDir);
      _ = BrokerProcessManager.DisableAutostart();
      new BrokerIdentity(brokerDir).Remove();
      new BrokerErrorLog(brokerDir).Delete();
      AnsiConsole.MarkupLine("[green]Broker stopped, autostart disabled, and pairing material removed.[/]");
    }

    return 0;
  }

  private static bool IsHyperVServiceRegistered() {
    using var key = Registry.LocalMachine.OpenSubKey(
      @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Virtualization\GuestCommunicationServices\" +
      HyperVEndpoint.ServiceId);
    return key is not null;
  }

  private static bool TryParseOptions(string[] args, out ConfigureOptions options) {
    options = new ConfigureOptions();
    for (var i = 0; i < args.Length; i++)
      switch (args[i]) {
        case "--gpg": options = options with { Gpg = true }; break;
        case "--bridge": options = options with { Bridge = true }; break;
        case "--undo": options = options with { Undo = true }; break;
        case "--print-only": options = options with { PrintOnly = true }; break;
        case "--no-restart-agent": options = options with { NoRestartAgent = true }; break;
        case "--enable-gpg-agent": options = options with { EnableGpgAgent = true }; break;
        case "--enable-ssh-agent": options = options with { EnableSshAgent = true }; break;
        case "--autostart": options = options with { Autostart = true }; break;
        case "--start": options = options with { StartNow = true }; break;
        case "--clear-cache": options = options with { ClearCache = true }; break;
        case "--reset-broker": options = options with { ResetBroker = true }; break;
        case "--yes":
        case "-y": options = options with { AssumeYes = true }; break;
        case "--broker-dir" when i + 1 < args.Length:
          options = options with { BrokerDirectory = args[++i] };
          break;
        case "--distro" when i + 1 < args.Length:
          options = options with { Distribution = args[++i] };
          break;
        case "--relay-cert" when i + 1 < args.Length:
          options = options with { RelayCertificatePath = args[++i] };
          break;
        default:
          return false;
      }

    return true;
  }

  private sealed record ConfigureOptions(
    bool Gpg = false,
    bool Bridge = false,
    bool Undo = false,
    bool PrintOnly = false,
    bool NoRestartAgent = false,
    bool EnableGpgAgent = false,
    bool EnableSshAgent = false,
    bool Autostart = false,
    bool StartNow = false,
    bool ClearCache = false,
    bool ResetBroker = false,
    bool AssumeYes = false,
    string? BrokerDirectory = null,
    string? Distribution = null,
    string? RelayCertificatePath = null
  );
}
