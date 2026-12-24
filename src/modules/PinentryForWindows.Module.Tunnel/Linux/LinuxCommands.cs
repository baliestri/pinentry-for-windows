// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Runtime.Versioning;
using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Cli.Terminal;
using PinentryForWindows.Module.Tunnel.Commands;
using PinentryForWindows.Module.Tunnel.Config;

namespace PinentryForWindows.Module.Tunnel.Linux;

[SupportedOSPlatform("linux")]
internal static class LinuxCommands {
  public static IEnumerable<ICliCommand> Create(TunnelConfigStore store, TunnelService service) {
    yield return Targeted("start", "Start the tunnel in the background", service.StartAsync);
    yield return Targeted("stop", "Stop the tunnel, or only some of its targets",
      (targets, ct) => StopAsync(service, targets, ct));
    yield return Targeted("run", "Run the tunnel in the foreground", async (targets, ct) =>
    {
      await service.RunAsync(targets, ct).ConfigureAwait(false);
      return 0;
    });
    yield return new TunnelCommand("status", "Show whether the tunnel is running", string.Empty,
      (args, _) => Task.FromResult(args.Length == 0 ? Status(service) : TunnelCommand.Misuse("status")),
      CommandGroup.Platform);
    yield return new TunnelCommand("service", "Manage the systemd user service", "<install|uninstall|status>",
      (args, ct) => args switch {
        ["install"] => service.InstallAsync(ct),
        ["uninstall"] => TunnelService.UninstallAsync(ct),
        ["status"] => Task.FromResult(ServiceStatus()),
        var _ => Task.FromResult(TunnelCommand.Misuse("service"))
      }, CommandGroup.Platform);
    yield return new TunnelCommand("configure", "Choose what to forward and connect gpg to it", "[--yes]",
      (args, ct) => args is [] or ["--yes" or "-y"]
        ? ConfigureAsync(store, service, args.Length > 0, ct)
        : Task.FromResult(TunnelCommand.Misuse("configure")));
  }

  private static TunnelCommand Targeted(string name, string summary,
    Func<IReadOnlyList<TunnelTarget>, CancellationToken, Task<int>> run)
    => new(name, summary, "[gpg] [ssh]", (args, ct) =>
    {
      var targets = new List<TunnelTarget>();
      foreach (var arg in args) {
        if (!TunnelTargets.TryParse(arg, out var target)) {
          return Task.FromResult(TunnelCommand.Misuse(name));
        }

        targets.Add(target);
      }

      return run(targets, ct);
    }, CommandGroup.Platform);

  /// <summary>The tunnel is one process, so leaving some targets out means starting it again with the others.</summary>
  private static async Task<int> StopAsync(TunnelService service, IReadOnlyList<TunnelTarget> targets,
    CancellationToken ct) {
    if (targets.Count == 0 ||
        !service.TryGetRunning(out var running)) {
      return await service.StopAsync(ct).ConfigureAwait(false);
    }

    var served = running.Targets();
    var remaining = served.Except(targets).ToArray();
    if (remaining.Length == served.Count) {
      Console.WriteLine("The tunnel does not serve that.");
      return 0;
    }

    var stopped = await service.StopAsync(ct).ConfigureAwait(false);
    return remaining.Length == 0 ? stopped : await service.StartAsync(remaining, ct).ConfigureAwait(false);
  }

  private static async Task<int> ConfigureAsync(TunnelConfigStore store, TunnelService service, bool assumeYes,
    CancellationToken ct) {
    var targets = TunnelSetup.ChooseTargets(store, assumeYes).EnabledTargets();
    if (targets.Contains(TunnelTarget.Gpg)) {
      await CheckGnuPgAsync(assumeYes, ct).ConfigureAwait(false);
    }

    if (targets.Count > 0 &&
        CliOutput.Confirm("Start the tunnel with your session, as a systemd user service?", false, assumeYes)) {
      return await service.InstallAsync(ct).ConfigureAwait(false);
    }

    if (service.TryGetRunning(out var _)) {
      Console.WriteLine(TunnelSetup.RESTART_HINT);
    }
    else if (targets.Count > 0) {
      Console.WriteLine("Start it with: pfw tunnel start");
    }

    return 0;
  }

  /// <summary>
  ///   gpg uses the tunnel only when <c>gpg.conf</c> has <c>no-autostart</c>. Adding it is up to the user, because gpg
  ///   then stops using the agent of the distribution; moving it from the file where it breaks gpg-agent is offered.
  /// </summary>
  private static async Task CheckGnuPgAsync(bool assumeYes, CancellationToken ct) {
    if (await GnuPgForwarding.TryResolveDirectoryAsync("homedir", ct).ConfigureAwait(false) is not { } home) {
      return;
    }

    if (GnuPgForwarding.HasMisplacedNoAutostart(home) &&
        CliOutput.Confirm("gpg-agent.conf has 'no-autostart', which belongs in gpg.conf. Move it?", true, assumeYes)) {
      await GnuPgForwarding.MoveNoAutostartAsync(home, ct).ConfigureAwait(false);
      Console.WriteLine("Moved it. The previous file is next to it, with .pfw-backup in its name.");
    }

    if (!GnuPgForwarding.IsForwardingMode(home)) {
      Console.WriteLine(
        "gpg still uses the agent of this distribution. To use the Windows keys, add 'no-autostart' to " +
        "gpg.conf before starting the tunnel.");
    }
  }

  private static int Status(TunnelService service) {
    if (!service.TryGetRunning(out var running)) {
      Console.WriteLine("The tunnel is not running.");
      return 1;
    }

    Console.WriteLine($"The tunnel is running ({running.Describe()}).");
    return 0;
  }

  private static int ServiceStatus() {
    var unit = TunnelService.UnitPath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    var installed = File.Exists(unit);
    Console.WriteLine(installed
      ? $"Installed: {unit}. Details: systemctl --user status {TunnelService.UNIT_NAME}"
      : "The systemd user service is not installed.");
    return installed ? 0 : 1;
  }
}
