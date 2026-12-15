// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Errors;
using PinentryForWindows.Relay.Cli;
using PinentryForWindows.Relay.Diagnostics;
using PinentryForWindows.Relay.Relay;
using PinentryForWindows.Relay.Security;

if (!OperatingSystem.IsLinux()) {
  PfwErrorReporter.Report(PfwErrorCode.UnsupportedPlatform);
  return 1;
}

using var stop = new CancellationTokenSource();
var productVersion = typeof(RelayIdentity).Assembly.GetName().Version?.ToString() ?? "unknown";
Console.CancelKeyPress += (_, e) =>
{
  e.Cancel = true;
  stop.Cancel();
};

try {
  VerboseLog.Write(VerboseEvent.CommandStarted);
  if (args.Length == 0) {
    await RelayRunner.RunAsync(new RelayIdentity(DefaultRelayDirectory()), stop.Token).ConfigureAwait(false);
    return 0;
  }

  var commandArgs = RelayCliConsole.StripGlobalOptions(args);
  switch (commandArgs) {
    case ["--version" or "-V"]:
      RelayCliConsole.WriteVersion(productVersion);
      return 0;
    case ["--help" or "-h"]:
      RelayCliConsole.WriteHelp(productVersion);
      return 0;
    case ["help", var helpCommand] when RelayCliConsole.WriteCommandHelp(helpCommand):
      return 0;
    case [var subCommand, "--help" or "-h"] when RelayCliConsole.WriteCommandHelp(subCommand):
      return 0;
    case ["doctor", ..]:
      return await RunDoctorAsync(commandArgs[1..], productVersion, stop.Token).ConfigureAwait(false);
    case ["configure", ..]:
      return await RelayConfigureCommand.RunAsync(commandArgs[1..], DefaultRelayDirectory(), stop.Token)
        .ConfigureAwait(false);
    case ["identity", ..]:
      return RunIdentity(commandArgs[1..]);
    case ["agent", ..]:
      return await RunAgentAsync(commandArgs[1..], stop.Token).ConfigureAwait(false);
    case ["--run", var runDir]:
      await RelayRunner.RunAsync(new RelayIdentity(runDir), stop.Token).ConfigureAwait(false);
      return 0;
    default:
      PfwErrorReporter.Report(PfwErrorCode.UnknownCommand, fix: "pfw-relay --help");
      RelayCliConsole.WriteHelp(productVersion, Console.Error);
      return 2;
  }
}
catch (OperationCanceledException) {
  return 1;
}
catch (Exception error) {
  // In pinentry mode stderr belongs to gpg-agent, so only fixed text is written.
  PfwErrorReporter.Report(error, args is not ([] or ["--run", ..]));
  return 1;
}

static string DefaultRelayDirectory() {
  return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
    ".config", "PinentryForWindows", "relay");
}

static async Task<int> RunDoctorAsync(string[] tail, string productVersion, CancellationToken ct) {
  var fix = false;
  var assumeYes = false;
  var relayDir = DefaultRelayDirectory();
  for (var i = 0; i < tail.Length; i++)
    switch (tail[i]) {
      case "--fix": fix = true; break;
      case "--yes":
      case "-y": assumeYes = true; break;
      case "--dir" when i + 1 < tail.Length: relayDir = tail[++i]; break;
      default:
        PfwErrorReporter.Report(PfwErrorCode.InvalidOption, fix: "pfw-relay doctor --help");
        return 2;
    }

  return await RelayDoctorCommand.RunAsync(productVersion, relayDir, fix, assumeYes, ct).ConfigureAwait(false);
}

static int RunIdentity(string[] tail) {
  if (!TryExtractOptionalDir(tail, out var relayDir, out var positional)) {
    PfwErrorReporter.Report(PfwErrorCode.InvalidOption, "--dir needs a directory", "pfw-relay identity --help");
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
      PfwErrorReporter.Report(positional is ["init" or "renew" or "trust-broker" or "remove", ..]
        ? PfwErrorCode.InvalidOption
        : PfwErrorCode.UnknownCommand, fix: "pfw-relay identity --help");
      return 2;
  }
}

static async Task<int> RunAgentAsync(string[] tail, CancellationToken ct) {
  if (!TryExtractOptionalDir(tail, out var relayDir, out var positional)) {
    PfwErrorReporter.Report(PfwErrorCode.InvalidOption, "--dir needs a directory", "pfw-relay agent --help");
    return 2;
  }

  var ssh = positional is ["run" or "start", ..] or ["service", "install", ..] &&
            positional.Contains("--ssh", StringComparer.Ordinal);
  if (ssh) {
    positional = positional.Where(static value => !string.Equals(value, "--ssh", StringComparison.Ordinal)).ToArray();
  }

  switch (positional) {
    case var _ when positional.Any(static value => value.StartsWith("--", StringComparison.Ordinal)):
      PfwErrorReporter.Report(PfwErrorCode.InvalidOption, fix: "pfw-relay agent --help");
      return 2;
    case ["run"]:
    case ["run", var _]:
    {
      var socket = positional.Length == 2 ? positional[1] : AgentServiceManager.DefaultSocketPath();
      await AgentSocketRelay.RunAsync(new RelayIdentity(relayDir), socket,
        ssh ? AgentServiceManager.SshSocketPathFor(socket) : null, ct).ConfigureAwait(false);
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
      PfwErrorReporter.Report(positional is ["run" or "start" or "stop" or "status" or "service", ..]
        ? PfwErrorCode.InvalidOption
        : PfwErrorCode.UnknownCommand, fix: "pfw-relay agent --help");
      return 2;
  }
}

static bool TryExtractOptionalDir(string[] args, out string relayDirectory, out string[] positional) {
  relayDirectory = DefaultRelayDirectory();
  var list = new List<string>(args.Length);
  for (var i = 0; i < args.Length; i++)
    if (string.Equals(args[i], "--dir", StringComparison.Ordinal)) {
      if (i + 1 >= args.Length ||
          string.IsNullOrWhiteSpace(args[i + 1])) {
        positional = [];
        return false;
      }

      relayDirectory = args[++i];
    }
    else {
      list.Add(args[i]);
    }

  positional = list.ToArray();
  return true;
}
