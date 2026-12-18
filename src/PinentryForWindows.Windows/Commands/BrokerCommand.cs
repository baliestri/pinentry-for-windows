// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Cli.Terminal;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Windows.Broker;
using PinentryForWindows.Windows.Cache;
using PinentryForWindows.Windows.Diagnostics;
using PinentryForWindows.Windows.Ui;
using Spectre.Console;
using static PinentryForWindows.Cli.Terminal.CliTheme;

namespace PinentryForWindows.Windows.Commands;

internal sealed class BrokerCommand(ProductInfo product) : ICliCommand {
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
      ($"[{COMMAND}]run[/] [{ARGUMENT}][[<DIR>]] [[OPTIONS]][/]", "Run the broker in the foreground"),
      ($"[{COMMAND}]start[/] [{ARGUMENT}][[<DIR>]] [[OPTIONS]][/]", "Start the broker hidden in the background"),
      ($"[{COMMAND}]stop[/] [{ARGUMENT}][[<DIR>]][/]", "Stop the background broker"),
      ($"[{COMMAND}]status[/] [{ARGUMENT}][[<DIR>]][/]", "Check if the background broker is running"),
      ($"[{COMMAND}]autostart enable[/] [{ARGUMENT}][[<DIR>]] [[OPTIONS]][/]", "Enable HKCU sign-in autostart"),
      ($"[{COMMAND}]autostart disable[/]", "Remove HKCU sign-in autostart"),
      ($"[{COMMAND}]vm-id[/] [{ARGUMENT}]<DISTRO>[/]", "Print the running WSL2 VM ID for a distribution")
    ]);
    CliOutput.WriteList(console, "Options for run, start and autostart enable:", [
      ($"[{COMMAND}]--enable-gpg-agent[/]", "Forward S.gpg-agent.extra to clients granted pfw-gpg-agent-extra/1"),
      ($"[{COMMAND}]--gpg-extra-socket[/] [{ARGUMENT}]<PATH>[/]", "Override the S.gpg-agent.extra socket file"),
      ($"[{COMMAND}]--enable-ssh-agent[/]", "Let clients granted pfw-ssh-agent/1 use the Windows SSH keys"),
      ($"[{COMMAND}]--ssh-agent-pipe[/] [{ARGUMENT}]<NAME>[/]", "Override the SSH agent pipe (openssh-ssh-agent)")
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
      case ["run", ..] when TryParseBrokerInvocation(args[1..], out var runDir, out var runOptions):
        return await RunHostAsync(runDir, runOptions, ct).ConfigureAwait(false);
      case ["start", ..] when TryParseBrokerInvocation(args[1..], out var startDir, out var startOptions):
        return await BrokerProcessManager.StartAsync(startDir, startOptions, ct).ConfigureAwait(false);
      case ["stop"]:
        return BrokerProcessManager.Stop(BrokerProcessManager.DefaultBrokerDirectory);
      case ["stop", var stopDir] when !stopDir.StartsWith("--", StringComparison.Ordinal):
        return BrokerProcessManager.Stop(stopDir);
      case ["status"]:
        return BrokerProcessManager.Status(BrokerProcessManager.DefaultBrokerDirectory);
      case ["status", var statusDir] when !statusDir.StartsWith("--", StringComparison.Ordinal):
        return BrokerProcessManager.Status(statusDir);
      case ["autostart", "enable", ..]
        when TryParseBrokerInvocation(args[2..], out var autoDir, out var autoOptions):
        return BrokerProcessManager.EnableAutostart(autoDir, autoOptions);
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

  internal static bool TryParseBrokerInvocation(string[] tail, out string brokerDirectory, out BrokerOptions options) {
    options = new BrokerOptions();
    var index = 0;
    if (tail.Length > 0 &&
        !tail[0].StartsWith("--", StringComparison.Ordinal)) {
      brokerDirectory = tail[0];
      index = 1;
    }
    else {
      brokerDirectory = BrokerProcessManager.DefaultBrokerDirectory;
    }

    for (var i = index; i < tail.Length; i++)
      switch (tail[i]) {
        case "--enable-gpg-agent":
          options = options with { EnableGpgAgent = true };
          break;
        case "--gpg-extra-socket" when i + 1 < tail.Length && !string.IsNullOrWhiteSpace(tail[i + 1]):
          options = options with { GpgExtraSocketPath = tail[++i] };
          break;
        case "--enable-ssh-agent":
          options = options with { EnableSshAgent = true };
          break;
        case "--ssh-agent-pipe"
          when i + 1 < tail.Length && SshAgentConnector.TryNormalizePipe(tail[i + 1], out var pipeName):
          options = options with { SshAgentPipe = pipeName };
          i++;
          break;
        default:
          return false;
      }

    return (options.GpgExtraSocketPath is null || options.EnableGpgAgent) &&
           (options.SshAgentPipe is null || options.EnableSshAgent);
  }

  private async Task<int> RunHostAsync(string directory, BrokerOptions options, CancellationToken ct) {
    VerboseLog.Write(VerboseEvent.BrokerStarted);
    var errorLog = new BrokerErrorLog(directory);
    var host = new BrokerHost(new BrokerIdentity(directory), new UiCoordinator(ReportAndLog),
      PinentryPaths.CreateCache(ReportAndLog), product.Version, options, errorLog);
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

  private static void ReportUsage(string[] tail) {
    if (tail.Contains("--gpg-extra-socket", StringComparer.Ordinal) &&
        !tail.Contains("--enable-gpg-agent", StringComparer.Ordinal)) {
      ErrorReporter.Report(ErrorCode.InvalidOption, "--gpg-extra-socket requires --enable-gpg-agent",
        "pfw broker --help");
      return;
    }

    if (tail.Contains("--ssh-agent-pipe", StringComparer.Ordinal)) {
      ErrorReporter.Report(ErrorCode.InvalidOption,
        "--ssh-agent-pipe requires --enable-ssh-agent and the name of a local pipe", "pfw broker --help");
      return;
    }

    ErrorReporter.Report(
      tail is ["init" or "renew" or "reset" or "run" or "start" or "stop" or "status" or "autostart" or "vm-id", ..]
        ? ErrorCode.InvalidOption
        : ErrorCode.UnknownCommand, fix: "pfw broker --help");
  }
}
