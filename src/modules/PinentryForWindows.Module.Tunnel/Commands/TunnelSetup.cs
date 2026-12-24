// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Cli.Terminal;
using PinentryForWindows.Module.Tunnel.Config;

namespace PinentryForWindows.Module.Tunnel.Commands;

/// <summary>What <c>pfw tunnel configure</c> and <c>status</c> share on both systems.</summary>
internal static class TunnelSetup {
  public const string RESTART_HINT =
    "Restart the tunnel to apply it: pfw tunnel stop, then pfw tunnel start (or restart its service).";

  /// <summary>Asks about each target, with the current state as the default, and saves the answers.</summary>
  public static TunnelConfig ChooseTargets(TunnelConfigStore store, bool assumeYes) {
    var config = store.Load();
    config = config.With(TunnelTarget.Gpg,
      CliOutput.Confirm("Forward gpg-agent, to use the Windows GnuPG keys in WSL2?", config.Gpg, assumeYes));
    config = config.With(TunnelTarget.Ssh,
      CliOutput.Confirm("Forward the SSH agent, to use the Windows SSH keys in WSL2?", config.Ssh, assumeYes));
    store.Save(config);
    WriteTargets(config);
    return config;
  }

  public static void WriteTargets(TunnelConfig config) {
    foreach (var target in Enum.GetValues<TunnelTarget>())
      Console.WriteLine($"{target.Name()}: {(config.IsEnabled(target) ? "enabled" : "disabled")}");
  }
}
