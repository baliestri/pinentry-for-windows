// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Security.Cryptography.X509Certificates;
using System.Text;
using PinentryForWindows.Broker;
using PinentryForWindows.Cache;
using PinentryForWindows.Cli;
using PinentryForWindows.Core.Protocol;
using PinentryForWindows.Diagnostics;
using PinentryForWindows.Transport;
using PinentryForWindows.Ui;

if (args is ["--ui-helper", var _, var _]) {
  return await UiHelper.RunAsync(args[1], args[2]).ConfigureAwait(false);
}

using var stop = new CancellationTokenSource();
var productVersion = typeof(PinentryPaths).Assembly.GetName().Version?.ToString() ?? "unknown";
Console.CancelKeyPress += (_, e) =>
{
  e.Cancel = true;
  stop.Cancel();
};

try {
  switch (args) {
    case ["--version"]:
      Console.WriteLine($"pfw {productVersion}");
      return 0;
    case ["--init-broker", var _]:
    {
      var identity = new BrokerIdentity(args[1]);
      using var certificate = identity.GetOrCreateServerCertificate();
      Console.WriteLine($"Broker public certificate: {identity.PublicCertificatePath}");
      return 0;
    }
    case ["--approve-client", var _, var _, var _]:
      new BrokerIdentity(args[1]).ApproveClient(args[2], args[3]);
      Console.WriteLine("Client paired.");
      return 0;
    case ["--approve-agent", var _, var _]:
      new BrokerIdentity(args[1]).ApproveAgentClient(args[2]);
      Console.WriteLine("Client approved for gpg-agent-extra forwarding.");
      return 0;
    case ["--revoke-agent", var _, var _]:
    {
      using var certificate = X509CertificateLoader.LoadCertificateFromFile(args[2]);
      new BrokerIdentity(args[1]).RevokeAgentClient(certificate);
      Console.WriteLine("Client gpg-agent-extra access revoked.");
      return 0;
    }
    case ["--replace-client", var _, var _, var _]:
      new BrokerIdentity(args[1]).ReplaceClient(args[2], args[3]);
      Console.WriteLine("Client pairing replaced.");
      return 0;
    case ["--renew-broker", var _]:
    {
      var identity = new BrokerIdentity(args[1]);
      identity.RenewServerCertificate();
      Console.WriteLine($"Broker certificate renewed: {identity.PublicCertificatePath}");
      Console.WriteLine("Restart the broker and pin the new certificate in every paired WSL relay.");
      return 0;
    }
    case ["--revoke-client", var _, var _]:
    {
      using var certificate = X509CertificateLoader.LoadCertificateFromFile(args[2]);
      new BrokerIdentity(args[1]).RevokeClient(certificate);
      Console.WriteLine("Client revoked.");
      return 0;
    }
    case ["--reset-broker", var _]:
      new BrokerIdentity(args[1]).Remove();
      Console.WriteLine("Broker pairing material removed.");
      return 0;
    case ["--vm-id", var _]:
    {
      var vmId = await VmIdProvider.TryGetAsync(args[1], stop.Token).ConfigureAwait(false);
      Console.WriteLine(vmId?.ToString("D") ?? "not running");
      return 0;
    }
    case ["--broker", ..]:
      if (TryParseBrokerInvocation(args[1..], out var brokerDir, out var brokerOptions)) {
        VerboseLog.Write(VerboseEvent.BrokerStarted);
        var host = new BrokerHost(new BrokerIdentity(brokerDir),
          new UiCoordinator(), PinentryPaths.CreateCache(), productVersion, brokerOptions);
        await host.RunAsync(stop.Token).ConfigureAwait(false);
        return 0;
      }

      break;
    case ["--broker-start", ..]:
      if (TryParseBrokerInvocation(args[1..], out var startDir, out var startOptions)) {
        return await BrokerProcessManager.StartAsync(startDir, startOptions, stop.Token).ConfigureAwait(false);
      }

      break;
    case ["--broker-stop"]:
      return BrokerProcessManager.Stop(BrokerProcessManager.DefaultBrokerDirectory);
    case ["--broker-stop", var stopDir] when !stopDir.StartsWith("--", StringComparison.Ordinal):
      return BrokerProcessManager.Stop(stopDir);
    case ["--broker-status"]:
      return BrokerProcessManager.Status(BrokerProcessManager.DefaultBrokerDirectory);
    case ["--broker-status", var statusDir] when !statusDir.StartsWith("--", StringComparison.Ordinal):
      return BrokerProcessManager.Status(statusDir);
    case ["--broker-autostart-enable", ..]:
      if (TryParseBrokerInvocation(args[1..], out var autostartDir, out var autostartOptions)) {
        return BrokerProcessManager.EnableAutostart(autostartDir, autostartOptions);
      }

      break;
    case ["--broker-autostart-disable"]:
      return BrokerProcessManager.DisableAutostart();
  }

  if (args.Length != 0) {
    VerboseLog.Write(VerboseEvent.CommandStarted);
    return await PinentryCli.RunAsync(args, stop.Token).ConfigureAwait(false);
  }

  VerboseLog.Write(VerboseEvent.LocalSessionStarted);
  Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
  var nativeEncoding = Encoding.GetEncoding(0, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
  await PinentryProtocol.RunAsync(new StandardIoDuplexStream(Console.OpenStandardInput(), Console.OpenStandardOutput()),
      "windows", true, new UiCoordinator(), PinentryPaths.CreateCache(), stop.Token, productVersion, nativeEncoding)
    .ConfigureAwait(false);
  return 0;
}
catch (OperationCanceledException) {
  return 1;
}
catch (Exception error) {
  Console.Error.WriteLine($"Pinentry operation failed: {error.GetType().Name}.");
  return 1;
}

static bool TryParseBrokerInvocation(string[] tail, out string brokerDirectory, out BrokerOptions options) {
  var index = 0;
  if (tail.Length > 0 &&
      !tail[0].StartsWith("--", StringComparison.Ordinal)) {
    brokerDirectory = tail[0];
    index = 1;
  }
  else {
    brokerDirectory = BrokerProcessManager.DefaultBrokerDirectory;
  }

  return TryParseBrokerOptions(tail[index..], out options);
}

static bool TryParseBrokerOptions(string[] extraArgs, out BrokerOptions options) {
  var enableGpgAgent = false;
  string? extraSocketPath = null;

  for (var index = 0; index < extraArgs.Length; index++)
    switch (extraArgs[index]) {
      case "--enable-gpg-agent":
        enableGpgAgent = true;
        break;
      case "--gpg-extra-socket":
        if (index + 1 >= extraArgs.Length ||
            string.IsNullOrWhiteSpace(extraArgs[index + 1])) {
          options = new BrokerOptions();
          return false;
        }

        extraSocketPath = extraArgs[++index];
        break;
      default:
        options = new BrokerOptions();
        return false;
    }

  if (extraSocketPath is not null &&
      !enableGpgAgent) {
    options = new BrokerOptions();
    return false;
  }

  options = new BrokerOptions(enableGpgAgent, extraSocketPath);
  return true;
}
