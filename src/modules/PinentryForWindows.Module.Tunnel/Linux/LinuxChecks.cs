// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Runtime.Versioning;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Contracts.Modules;
using PinentryForWindows.Module.Tunnel.Commands;
using PinentryForWindows.Module.Tunnel.Config;

namespace PinentryForWindows.Module.Tunnel.Linux;

[SupportedOSPlatform("linux")]
internal static class LinuxChecks {
  private const string GPG = "gpg";
  private const string SSH = "ssh";

  public static async Task<IReadOnlyList<ModuleDoctorItem>> RunAsync(TunnelConfig config, TunnelService service,
    CancellationToken ct) {
    TunnelPidRecord? running = service.TryGetRunning(out var record) ? record : null;
    var checks = new List<ModuleDoctorItem> { Tunnel(config.EnabledTargets(), running) };
    if (Unit() is { } unit) {
      checks.Add(unit);
    }

    if (config.Gpg) {
      checks.Add(await GnuPgAsync(running?.GpgSocket, ct).ConfigureAwait(false));
    }

    if (config.Ssh) {
      checks.Add(SshSocket(running?.SshSocket, Environment.GetEnvironmentVariable("SSH_AUTH_SOCK")));
    }

    return checks;
  }

  internal static ModuleDoctorItem Forwarding(string home, string agentSocket, string? tunnelSocket) {
    if (GnuPgForwarding.HasMisplacedNoAutostart(home)) {
      return new ModuleDoctorItem(ModuleCheckState.Fail, GPG,
        "'no-autostart' is in gpg-agent.conf, where it stops gpg-agent; to move it: pfw tunnel configure");
    }

    if (!GnuPgForwarding.IsForwardingMode(home)) {
      return new ModuleDoctorItem(ModuleCheckState.Info, GPG,
        "uses the agent of this distribution; to use the tunnel, add 'no-autostart' to gpg.conf and restart it");
    }

    if (tunnelSocket is null) {
      return new ModuleDoctorItem(ModuleCheckState.Warn, GPG,
        "is set to use the tunnel, which is not serving gpg; run: pfw tunnel start");
    }

    return GnuPgForwarding.Inspect(agentSocket, tunnelSocket) switch {
      GnuPgForwarding.LinkState.Linked => new ModuleDoctorItem(ModuleCheckState.Ok, GPG, "uses the tunnel"),
      GnuPgForwarding.LinkState.Occupied => new ModuleDoctorItem(ModuleCheckState.Warn, GPG,
        "another agent is serving its socket; run 'gpgconf --kill gpg-agent' and restart the tunnel"),
      var _ => new ModuleDoctorItem(ModuleCheckState.Warn, GPG,
        "its socket does not point to the tunnel; restart the tunnel to link it")
    };
  }

  internal static ModuleDoctorItem SshSocket(string? served, string? sshAuthSock) {
    if (served is null) {
      return new ModuleDoctorItem(ModuleCheckState.Info, SSH, "not served; run: pfw tunnel start");
    }

    return string.Equals(served, sshAuthSock, StringComparison.Ordinal)
      ? new ModuleDoctorItem(ModuleCheckState.Ok, SSH, $"SSH_AUTH_SOCK points to {served}")
      : new ModuleDoctorItem(ModuleCheckState.Warn, SSH,
        $"served, but SSH_AUTH_SOCK does not point to it; run: export SSH_AUTH_SOCK=\"{served}\"");
  }

  private static async Task<ModuleDoctorItem> GnuPgAsync(string? tunnelSocket, CancellationToken ct) {
    var home = GnuPgForwarding.TryResolveDirectoryAsync("homedir", ct);
    var agentSocket = GnuPgForwarding.TryResolveDirectoryAsync("agent-socket", ct);
    return await home.ConfigureAwait(false) is { } homeDirectory &&
           await agentSocket.ConfigureAwait(false) is { } agentSocketPath
      ? Forwarding(homeDirectory, agentSocketPath, tunnelSocket)
      : new ModuleDoctorItem(ModuleCheckState.Warn, GPG, ErrorCatalog.Get(ErrorCode.GpgConfFailed).Title,
        (int)ErrorCode.GpgConfFailed);
  }

  private static ModuleDoctorItem Tunnel(IReadOnlyList<TunnelTarget> enabled, TunnelPidRecord? running) {
    const string TITLE = "tunnel";
    if (running is { } current) {
      return enabled.All(target => current.SocketFor(target) is not null)
        ? new ModuleDoctorItem(ModuleCheckState.Ok, TITLE, $"running ({current.Describe()})")
        : new ModuleDoctorItem(ModuleCheckState.Warn, TITLE, "running without every enabled target; restart it");
    }

    return new ModuleDoctorItem(ModuleCheckState.Info, TITLE,
      enabled.Count == 0
        ? "nothing is enabled; run: pfw tunnel configure"
        : "not running; run: pfw tunnel start");
  }

  private static ModuleDoctorItem? Unit() {
    const string TITLE = "service";
    var path = TunnelService.UnitPath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    if (!File.Exists(path)) {
      return null;
    }

    return string.Equals(File.ReadAllText(path), TunnelService.FormatUnit(CoreProcess.Path), StringComparison.Ordinal)
      ? new ModuleDoctorItem(ModuleCheckState.Ok, TITLE, "installed")
      : new ModuleDoctorItem(ModuleCheckState.Warn, TITLE,
        "was written for another pfw; run: pfw tunnel service install");
  }
}
