// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Relay.Diagnostics;
using PinentryForWindows.Relay.Relay;
using PinentryForWindows.Relay.Security;

if (!OperatingSystem.IsLinux()) {
  Console.Error.WriteLine("The relay requires Linux under WSL2.");
  return 1;
}

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
  e.Cancel = true;
  stop.Cancel();
};

try {
  VerboseLog.Write(VerboseEvent.CommandStarted);
  switch (args) {
    case ["--version"]:
      Console.WriteLine($"pfw-relay {typeof(RelayIdentity).Assembly.GetName().Version?.ToString() ?? "unknown"}");
      return 0;
    case ["--init", var _]:
    {
      var identity = new RelayIdentity(args[1]);
      identity.Create();
      Console.WriteLine($"Relay public certificate: {identity.PublicCertificatePath}");
      return 0;
    }
    case ["--renew", var _]:
    {
      var identity = new RelayIdentity(args[1]);
      identity.Renew();
      Console.WriteLine($"Relay certificate renewed: {identity.PublicCertificatePath}");
      Console.WriteLine("Pair it on Windows with pfw.exe --replace-client before the next use.");
      return 0;
    }
    case ["--trust-broker", var _, var _]:
      new RelayIdentity(args[1]).TrustBroker(args[2]);
      Console.WriteLine("Broker identity pinned.");
      return 0;
    case ["--trust-broker", var _, var _, "--replace"]:
      new RelayIdentity(args[1]).TrustBroker(args[2], true);
      Console.WriteLine("Broker identity replaced.");
      return 0;
    case ["--remove-identity", var _]:
      new RelayIdentity(args[1]).Remove();
      Console.WriteLine("Relay identity removed.");
      return 0;
    case ["--agent-socket", ..]:
      if (TryParseAgentArgs(args[1..], out var listenSocket, out var listenRelayDir)) {
        await AgentSocketRelay.RunAsync(new RelayIdentity(listenRelayDir), listenSocket, stop.Token)
          .ConfigureAwait(false);
        return 0;
      }

      break;
    case ["--agent-start", ..]:
      if (TryParseAgentArgs(args[1..], out var startSocket, out var startRelayDir)) {
        return await AgentServiceManager.StartAsync(new RelayIdentity(startRelayDir), startRelayDir, startSocket,
          stop.Token).ConfigureAwait(false);
      }

      break;
    case ["--agent-stop"]:
      return await AgentServiceManager.StopAsync(DefaultRelayDirectory(), stop.Token).ConfigureAwait(false);
    case ["--agent-stop", "--run", var stopRelayDir]:
      return await AgentServiceManager.StopAsync(stopRelayDir, stop.Token).ConfigureAwait(false);
    case ["--agent-status"]:
      return AgentServiceManager.Status(DefaultRelayDirectory());
    case ["--agent-status", "--run", var statusRelayDir]:
      return AgentServiceManager.Status(statusRelayDir);
    case ["--agent-service-install", ..]:
      if (TryParseAgentArgs(args[1..], out var serviceSocket, out var serviceRelayDir)) {
        return await AgentServiceManager.InstallSystemdServiceAsync(serviceRelayDir, serviceSocket, stop.Token)
          .ConfigureAwait(false);
      }

      break;
    case ["--agent-service-uninstall"]:
      return await AgentServiceManager.UninstallSystemdServiceAsync(stop.Token).ConfigureAwait(false);
    case ["--run", var _, "--agent-socket", var _]:
      await AgentSocketRelay.RunAsync(new RelayIdentity(args[1]), args[3], stop.Token)
        .ConfigureAwait(false);
      return 0;
  }

  string directory;

  if (args is ["--run", var _]) {
    directory = args[1];
  }
  else if (args.Length == 0) {
    directory = DefaultRelayDirectory();
  }
  else {
    Console.Error.WriteLine("Unsupported relay command.");
    return 2;
  }

  await RelayRunner.RunAsync(new RelayIdentity(directory), stop.Token).ConfigureAwait(false);
  return 0;
}
catch (OperationCanceledException) {
  return 1;
}
catch (IdentityExpiredException error) {
  Console.Error.WriteLine(error.Message);
  return 1;
}
catch (Exception error) {
  Console.Error.WriteLine($"Relay unavailable: {error.GetType().Name}.");
  return 1;
}

static string DefaultRelayDirectory() {
  return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
    ".config", "PinentryForWindows", "relay");
}

static bool TryParseAgentArgs(string[] tail, out string socketPath, out string relayDirectory) {
  socketPath = AgentServiceManager.DefaultSocketPath();
  relayDirectory = DefaultRelayDirectory();

  var index = 0;
  if (tail.Length > 0 &&
      !tail[0].StartsWith("--", StringComparison.Ordinal)) {
    socketPath = tail[0];
    index = 1;
  }

  if (index == tail.Length) {
    return true;
  }

  if (tail.Length - index == 2 &&
      string.Equals(tail[index], "--run", StringComparison.Ordinal) &&
      !string.IsNullOrWhiteSpace(tail[index + 1])) {
    relayDirectory = tail[index + 1];
    return true;
  }

  return false;
}
