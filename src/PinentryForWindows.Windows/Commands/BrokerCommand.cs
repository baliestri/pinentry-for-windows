// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Cli.Terminal;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Windows.Broker;
using PinentryForWindows.Windows.Cache;
using PinentryForWindows.Windows.Diagnostics;
using PinentryForWindows.Windows.ModuleChannels;
using PinentryForWindows.Windows.Modules;
using PinentryForWindows.Windows.Ui;
using Spectre.Console;
using static PinentryForWindows.Cli.Terminal.CliTheme;

namespace PinentryForWindows.Windows.Commands;

internal sealed class BrokerCommand(ProductInfo product) : ICliCommand {
  private const string LEGACY_NOTICE =
    "pfw broker: ignoring gpg-agent and SSH forwarding options; forwarding moved to the tunnel module. " +
    "Run 'pfw doctor --fix' to update the autostart entry.";

  private readonly static string[] _legacySwitches = ["--enable-gpg-agent", "--enable-ssh-agent"];
  private readonly static string[] _legacyValues = ["--gpg-extra-socket", "--ssh-agent-pipe"];

  public string Name => "broker";
  public string Summary => "Manage the Windows WSL2 broker and autostart";
  public CommandGroup Group => CommandGroup.Platform;

  public void WriteHelp(IAnsiConsole console) {
    console.MarkupLine(
      $"[{ACCENT}]Usage:[/] [{COMMAND}]pfw broker[/] [{ARGUMENT}]<SUBCOMMAND>[/] [{ARGUMENT}][[OPTIONS]][/]");
    console.WriteLine();
    CliOutput.WriteList(console, "Subcommands:", [
      ($"[{COMMAND}]init[/] [{ARGUMENT}][[<DIR>]][/]", "Create or load the Windows broker identity"),
      ($"[{COMMAND}]renew[/] [{ARGUMENT}][[<DIR>]][/]", "Renew the broker certificate while keeping paired clients"),
      ($"[{COMMAND}]reset[/] [{ARGUMENT}][[<DIR>]][/]", "Remove local broker identity and paired clients"),
      ($"[{COMMAND}]run[/] [{ARGUMENT}][[<DIR>]][/]", "Run the broker in the foreground"),
      ($"[{COMMAND}]start[/] [{ARGUMENT}][[<DIR>]][/]", "Start the broker hidden in the background"),
      ($"[{COMMAND}]stop[/] [{ARGUMENT}][[<DIR>]][/]", "Stop the background broker"),
      ($"[{COMMAND}]status[/] [{ARGUMENT}][[<DIR>]][/]", "Check if the background broker is running"),
      ($"[{COMMAND}]autostart enable[/] [{ARGUMENT}][[<DIR>]][/]", "Enable HKCU sign-in autostart"),
      ($"[{COMMAND}]autostart disable[/]", "Remove HKCU sign-in autostart"),
      ($"[{COMMAND}]vm-id[/] [{ARGUMENT}]<DISTRO>[/]", "Print the running WSL2 VM ID for a distribution")
    ]);
  }

  public async Task<int> RunAsync(string[] args, CancellationToken ct) {
    switch (args) {
      case ["init"]:
      case ["init", var _]:
      {
        var dir = args.Length == 2 ? args[1] : BrokerProcessManager.DefaultBrokerDirectory;
        var identity = new BrokerIdentity(dir);
        using var certificate = identity.GetOrCreateServerCertificate();
        Console.WriteLine($"Broker public certificate: {identity.PublicCertificatePath}");
        return 0;
      }
      case ["renew"]:
      case ["renew", var _]:
      {
        var dir = args.Length == 2 ? args[1] : BrokerProcessManager.DefaultBrokerDirectory;
        var identity = new BrokerIdentity(dir);
        identity.RenewServerCertificate();
        Console.WriteLine($"Broker certificate renewed: {identity.PublicCertificatePath}");
        Console.WriteLine("Restart the broker and pin the new certificate in every paired WSL relay.");
        return 0;
      }
      case ["reset"]:
      case ["reset", var _]:
      {
        var dir = args.Length == 2 ? args[1] : BrokerProcessManager.DefaultBrokerDirectory;
        new BrokerIdentity(dir).Remove();
        new BrokerErrorLog(dir).Delete();
        Console.WriteLine("Broker pairing material removed.");
        return 0;
      }
      case ["run", ..] when TryParseInvocation(args[1..], out var runDir, out var runIgnored):
        ReportIgnoredLegacy(runIgnored);
        return await RunHostAsync(runDir, ct).ConfigureAwait(false);
      case ["start", ..] when TryParseInvocation(args[1..], out var startDir, out var startIgnored):
        ReportIgnoredLegacy(startIgnored);
        return await BrokerProcessManager.StartAsync(startDir, ct).ConfigureAwait(false);
      case ["stop"]:
        return BrokerProcessManager.Stop(BrokerProcessManager.DefaultBrokerDirectory);
      case ["stop", var stopDir] when !stopDir.StartsWith("--", StringComparison.Ordinal):
        return BrokerProcessManager.Stop(stopDir);
      case ["status"]:
        return BrokerProcessManager.Status(BrokerProcessManager.DefaultBrokerDirectory);
      case ["status", var statusDir] when !statusDir.StartsWith("--", StringComparison.Ordinal):
        return BrokerProcessManager.Status(statusDir);
      case ["autostart", "enable", ..]
        when TryParseInvocation(args[2..], out var autoDir, out var autoIgnored):
        ReportIgnoredLegacy(autoIgnored);
        return BrokerProcessManager.EnableAutostart(autoDir);
      case ["autostart", "disable"]:
        return BrokerProcessManager.DisableAutostart();
      case ["vm-id", var distribution]:
      {
        var vmId = await VmIdProvider.TryGetAsync(distribution, ct).ConfigureAwait(false);
        Console.WriteLine(vmId?.ToString("D") ?? "not running");
        return 0;
      }
      default:
        ReportUsage(args);
        return 2;
    }
  }

  /// <summary>
  ///   Parses <c>[DIR]</c>. Forwarding options written by 2.x autostart entries are accepted and ignored, so a sign-in
  ///   after the upgrade still starts the broker.
  /// </summary>
  internal static bool TryParseInvocation(string[] tail, out string brokerDirectory, out bool ignoredLegacy) {
    ignoredLegacy = false;
    var index = 0;
    if (tail.Length > 0 &&
        !tail[0].StartsWith("--", StringComparison.Ordinal)) {
      brokerDirectory = tail[0];
      index = 1;
    }
    else {
      brokerDirectory = BrokerProcessManager.DefaultBrokerDirectory;
    }

    for (var i = index; i < tail.Length; i++) {
      if (_legacySwitches.Contains(tail[i], StringComparer.Ordinal)) {
        ignoredLegacy = true;
        continue;
      }

      if (_legacyValues.Contains(tail[i], StringComparer.Ordinal) &&
          i + 1 < tail.Length &&
          !string.IsNullOrWhiteSpace(tail[i + 1])) {
        ignoredLegacy = true;
        i++;
        continue;
      }

      return false;
    }

    return true;
  }

  /// <summary>Whether an autostart command still carries forwarding options written by 2.x.</summary>
  internal static bool HasLegacyFlags(string autostartCommand)
    => _legacySwitches.Concat(_legacyValues)
      .Any(flag => autostartCommand.Contains(flag, StringComparison.Ordinal));

  /// <summary>Whether an autostart command names a gpg-agent socket or an SSH agent pipe of its own.</summary>
  internal static bool HasLegacyLocations(string autostartCommand)
    => _legacyValues.Any(flag => autostartCommand.Contains(flag, StringComparison.Ordinal));

  /// <summary>Targets of the tunnel module that a 2.x autostart command was forwarding.</summary>
  internal static IReadOnlyList<string> LegacyTargets(string autostartCommand) {
    var targets = new List<string>();
    if (autostartCommand.Contains("--enable-gpg-agent", StringComparison.Ordinal)) {
      targets.Add("gpg");
    }

    if (autostartCommand.Contains("--enable-ssh-agent", StringComparison.Ordinal)) {
      targets.Add("ssh");
    }

    return targets;
  }

  private static void ReportIgnoredLegacy(bool ignored) {
    if (ignored) {
      Console.Error.WriteLine(LEGACY_NOTICE);
    }
  }

  private async Task<int> RunHostAsync(string directory, CancellationToken ct) {
    VerboseLog.Write(VerboseEvent.BrokerStarted);
    var errorLog = new BrokerErrorLog(directory);
    var identity = new BrokerIdentity(directory);
    var host = new BrokerHost(identity, new UiCoordinator(ReportAndLog),
      PinentryPaths.CreateCache(ReportAndLog), product.Version, errorLog,
      new ModuleChannelRouter(WindowsModules.CreateCatalog(), identity.Clients,
        new ModuleSessionHost(ChildProcessGate.Start, WindowsModules.CorePath, ModuleSessionHost.DefaultExitTimeout)));
    try { await host.RunAsync(ct).ConfigureAwait(false); }
    catch (Exception error) when (error is not OperationCanceledException) {
      errorLog.Write(ErrorReporter.Classify(error));
      throw;
    }

    return 0;

    void ReportAndLog(ErrorCode code) {
      ErrorReporter.Report(code);
      errorLog.Write(code);
    }
  }

  private static void ReportUsage(string[] tail)
    => ErrorReporter.Report(
      tail is ["init" or "renew" or "reset" or "run" or "start" or "stop" or "status" or "autostart" or "vm-id", ..]
        ? ErrorCode.InvalidOption
        : ErrorCode.UnknownCommand, fix: "pfw broker --help");
}
