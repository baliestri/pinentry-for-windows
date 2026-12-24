// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Runtime.Versioning;
using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Module.Tunnel.Commands;

namespace PinentryForWindows.Module.Tunnel.Linux;

[SupportedOSPlatform("linux")]
internal static class LinuxCommands {
  public static IEnumerable<ICliCommand> Create(TunnelService service) {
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
