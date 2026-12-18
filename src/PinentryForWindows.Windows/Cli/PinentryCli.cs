// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Errors;
using PinentryForWindows.Windows.Broker;
using PinentryForWindows.Windows.Cache;
using PinentryForWindows.Windows.Diagnostics;
using PinentryForWindows.Windows.Ui;

namespace PinentryForWindows.Windows.Cli;

internal static class PinentryCli {
  public static async Task<int> RunAsync(string[] args, string productVersion, CancellationToken ct) {
    args = CliConsole.StripGlobalOptions(args);
    switch (args) {
      case ["--version" or "-V"]:
        CliConsole.WriteVersion(productVersion);
        return 0;
      case ["--help" or "-h"]:
        CliConsole.WriteHelp(productVersion);
        return 0;
      case ["help", var helpCommand] when CliConsole.WriteCommandHelp(helpCommand):
        return 0;
      case [var subCommand, "--help" or "-h"] when CliConsole.WriteCommandHelp(subCommand):
        return 0;
      case ["doctor", ..]:
        return await RunDoctorAsync(args[1..], productVersion, ct).ConfigureAwait(false);
      case ["configure", ..]:
        return await ConfigureCommand.RunAsync(args[1..], ct).ConfigureAwait(false);
      case ["cache", "clear", ..]:
        return await RunCacheClearAsync(args[2..], ct).ConfigureAwait(false);
      case ["broker", ..]:
        return await RunBrokerAsync(args[1..], productVersion, ct).ConfigureAwait(false);
      case ["client", ..]:
        return RunClient(args[1..]);
      default:
        PfwErrorReporter.Report(ErrorCode.UnknownCommand, fix: "pfw --help");
        CliConsole.WriteHelp(productVersion, Console.Error);
        return 2;
    }
  }

  private static async Task<int> RunDoctorAsync(string[] tail, string productVersion, CancellationToken ct) {
    var fix = false;
    var assumeYes = false;
    foreach (var arg in tail)
      switch (arg) {
        case "--fix": fix = true; break;
        case "--yes":
        case "-y": assumeYes = true; break;
        default:
          PfwErrorReporter.Report(ErrorCode.InvalidOption, fix: "pfw doctor --help");
          return 2;
      }

    return await PinentryDiagnostics.RunAsync(productVersion, fix, assumeYes, ct).ConfigureAwait(false);
  }

  private static async Task<int> RunCacheClearAsync(string[] tail, CancellationToken ct) {
    if (tail.Length > 1) {
      PfwErrorReporter.Report(ErrorCode.InvalidOption, "cache clear accepts at most one argument",
        "pfw cache --help");
      return 2;
    }

    var credentialRemoved = true;
    if (tail.Length == 0) {
      credentialRemoved = await PinentryPaths.CreateCache().ClearAllAsync(ct).ConfigureAwait(false);
    }
    else if (TryGrip(tail[0], out var grip)) {
      await PinentryPaths.CreateCache().RemoveAsync("windows", grip, ct).ConfigureAwait(false);
    }
    else if (LooksLikeDirectory(tail[0])) {
      credentialRemoved = await new WindowsPrfCache(Path.Combine(Path.GetFullPath(tail[0]), "cache"),
        new NativeWebAuthnPrf()).ClearAllAsync(ct).ConfigureAwait(false);
    }
    else {
      PfwErrorReporter.Report(ErrorCode.InvalidValue, "the argument is neither a 40-digit keygrip nor a directory",
        "pfw cache --help");
      return 2;
    }

    Console.WriteLine("Pinentry cache cleared (if present).");
    if (!credentialRemoved) {
      Console.WriteLine("The Windows Hello passkey could not be removed; if \"Pinentry for Windows\" is still " +
                        "listed under Settings > Accounts > Passkeys, delete it there.");
    }

    return 0;
  }

  private static async Task<int> RunBrokerAsync(string[] tail, string productVersion, CancellationToken ct) {
    switch (tail) {
      case ["init"]:
      case ["init", var _]:
      {
        var dir = tail.Length == 2 ? tail[1] : BrokerProcessManager.DefaultBrokerDirectory;
        var identity = new BrokerIdentity(dir);
        using var certificate = identity.GetOrCreateServerCertificate();
        Console.WriteLine($"Broker public certificate: {identity.PublicCertificatePath}");
        return 0;
      }
      case ["renew"]:
      case ["renew", var _]:
      {
        var dir = tail.Length == 2 ? tail[1] : BrokerProcessManager.DefaultBrokerDirectory;
        var identity = new BrokerIdentity(dir);
        identity.RenewServerCertificate();
        Console.WriteLine($"Broker certificate renewed: {identity.PublicCertificatePath}");
        Console.WriteLine("Restart the broker and pin the new certificate in every paired WSL relay.");
        return 0;
      }
      case ["reset"]:
      case ["reset", var _]:
      {
        var dir = tail.Length == 2 ? tail[1] : BrokerProcessManager.DefaultBrokerDirectory;
        new BrokerIdentity(dir).Remove();
        new BrokerErrorLog(dir).Delete();
        Console.WriteLine("Broker pairing material removed.");
        return 0;
      }
      case ["run", ..] when TryParseBrokerInvocation(tail[1..], out var runDir, out var runOptions):
        return await RunBrokerHostAsync(runDir, runOptions, productVersion, ct).ConfigureAwait(false);
      case ["start", ..] when TryParseBrokerInvocation(tail[1..], out var startDir, out var startOptions):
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
        when TryParseBrokerInvocation(tail[2..], out var autoDir, out var autoOptions):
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
        ReportBrokerUsage(tail);
        return 2;
    }
  }

  private static async Task<int> RunBrokerHostAsync(string directory, BrokerOptions options, string productVersion,
    CancellationToken ct) {
    VerboseLog.Write(VerboseEvent.BrokerStarted);
    var errorLog = new BrokerErrorLog(directory);
    var host = new BrokerHost(new BrokerIdentity(directory), new UiCoordinator(ReportAndLog),
      PinentryPaths.CreateCache(ReportAndLog), productVersion, options, errorLog);
    try { await host.RunAsync(ct).ConfigureAwait(false); }
    catch (Exception error) when (error is not OperationCanceledException) {
      errorLog.Write(PfwErrorReporter.Classify(error));
      throw;
    }

    return 0;

    void ReportAndLog(ErrorCode code) {
      PfwErrorReporter.Report(code);
      errorLog.Write(code);
    }
  }

  private static void ReportBrokerUsage(string[] tail) {
    if (tail.Contains("--gpg-extra-socket", StringComparer.Ordinal) &&
        !tail.Contains("--enable-gpg-agent", StringComparer.Ordinal)) {
      PfwErrorReporter.Report(ErrorCode.InvalidOption, "--gpg-extra-socket requires --enable-gpg-agent",
        "pfw broker --help");
      return;
    }

    if (tail.Contains("--ssh-agent-pipe", StringComparer.Ordinal)) {
      PfwErrorReporter.Report(ErrorCode.InvalidOption,
        "--ssh-agent-pipe requires --enable-ssh-agent and the name of a local pipe", "pfw broker --help");
      return;
    }

    PfwErrorReporter.Report(
      tail is ["init" or "renew" or "reset" or "run" or "start" or "stop" or "status" or "autostart" or "vm-id", ..]
        ? ErrorCode.InvalidOption
        : ErrorCode.UnknownCommand, fix: "pfw broker --help");
  }

  private static int RunClient(string[] tail) {
    if (!TryExtractOptionalBrokerDir(tail, out var brokerDir, out var positional)) {
      PfwErrorReporter.Report(ErrorCode.InvalidOption, "--broker-dir needs a directory", "pfw client --help");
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
        using var certificate = PfwCertificateFile.Load(certPath);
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
        using var certificate = PfwCertificateFile.Load(certPath);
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
        using var certificate = PfwCertificateFile.Load(certPath);
        new BrokerIdentity(brokerDir).RevokeSshClient(certificate);
        Console.WriteLine("Client access to the Windows SSH keys revoked.");
        return 0;
      }
      default:
        PfwErrorReporter.Report(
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

  private static bool TryGrip(string value, out string grip) {
    grip = value.Length == 42 && value[1] == '/' && value[0] is 'n' or 's' or 'u'
      ? value[2..]
      : value;
    if (grip.Length != 40 ||
        !grip.All(Uri.IsHexDigit)) {
      return false;
    }

    grip = grip.ToUpperInvariant();
    return true;
  }

  private static bool LooksLikeDirectory(string value)
    => Directory.Exists(value) || Path.IsPathFullyQualified(value) || value.StartsWith('.') || value.Contains('\\') ||
       value.Contains('/') &&
       !value.StartsWith("n/", StringComparison.Ordinal) &&
       !value.StartsWith("s/", StringComparison.Ordinal) &&
       !value.StartsWith("u/", StringComparison.Ordinal);
}
