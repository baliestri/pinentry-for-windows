// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Module.Tunnel.Config;

namespace PinentryForWindows.Module.Tunnel.Commands;

/// <summary><c>enable</c> and <c>disable</c>, the same on both systems except for the Windows locations.</summary>
internal static class TargetCommands {
  private static string EnableUsage
    => OperatingSystem.IsWindows()
      ? "gpg [--socket <FILE>] | ssh [--pipe <NAME>]"
      : "<gpg|ssh>";

  public static IEnumerable<ICliCommand> Create(TunnelConfigStore store) {
    yield return new TunnelCommand("enable", "Let the tunnel forward gpg-agent or SSH keys", EnableUsage,
      (args, _) => Task.FromResult(Enable(store, args)));
    yield return new TunnelCommand("disable", "Stop forwarding gpg-agent or SSH keys", "<gpg|ssh>",
      (args, _) => Task.FromResult(Disable(store, args)));
  }

  private static int Enable(TunnelConfigStore store, string[] args) {
    if (args.Length == 0 ||
        !TunnelTargets.TryParse(args[0], out var target)) {
      return TunnelCommand.Misuse("enable");
    }

    var config = store.Load().With(target, true);
    switch (args[1..]) {
      case []:
        break;
      case ["--socket", var socket] when OperatingSystem.IsWindows() && target is TunnelTarget.Gpg &&
                                         !string.IsNullOrWhiteSpace(socket):
        config = config with { GpgSocket = Path.GetFullPath(socket) };
        break;
      case ["--pipe", var value] when OperatingSystem.IsWindows() && target is TunnelTarget.Ssh &&
                                      PipeName.TryNormalize(value, out var pipe):
        config = config with { SshPipe = pipe };
        break;
      default:
        return TunnelCommand.Misuse("enable");
    }

    store.Save(config);
    Console.WriteLine($"The tunnel now forwards {target.Name()}.");
    Console.WriteLine(OperatingSystem.IsWindows()
      ? $"Each WSL2 client still needs permission: pfw tunnel allow <client> {target.Name()}"
      : "Restart the tunnel to apply it: pfw tunnel stop, then pfw tunnel start (or restart its service).");
    return 0;
  }

  private static int Disable(TunnelConfigStore store, string[] args) {
    if (args is not [var name] ||
        !TunnelTargets.TryParse(name, out var target)) {
      return TunnelCommand.Misuse("disable");
    }

    store.Save(store.Load().With(target, false));
    Console.WriteLine($"The tunnel no longer forwards {target.Name()}.");
    if (!OperatingSystem.IsWindows()) {
      Console.WriteLine("A tunnel that is already running keeps its sockets until it is restarted.");
    }

    return 0;
  }
}
