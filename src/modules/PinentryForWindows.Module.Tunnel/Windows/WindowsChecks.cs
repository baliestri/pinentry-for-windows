// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Contracts.Modules;
using PinentryForWindows.Module.Tunnel.Commands;
using PinentryForWindows.Module.Tunnel.Config;

namespace PinentryForWindows.Module.Tunnel.Windows;

/// <summary>Looks at the agents without connecting to them or starting them.</summary>
internal static class WindowsChecks {
  private const string GPG = "gpg-agent extra socket";
  private const string SSH = "ssh-agent pipe";

  public static async Task<IReadOnlyList<ModuleDoctorItem>> RunAsync(TunnelConfig config, CancellationToken ct)
    => [
      config.Gpg
        ? await ExtraSocketAsync(config.GpgSocket, ct).ConfigureAwait(false)
        : new ModuleDoctorItem(ModuleCheckState.Info, GPG, "not forwarded; to forward it: pfw tunnel enable gpg"),
      config.Ssh
        ? SshPipe(config.SshPipe ?? SshAgentConnector.DEFAULT_PIPE)
        : new ModuleDoctorItem(ModuleCheckState.Info, SSH, "not forwarded; to forward it: pfw tunnel enable ssh")
    ];

  internal static ModuleDoctorItem SshPipe(string pipe)
    => SshAgentConnector.PipeExists(pipe)
      ? new ModuleDoctorItem(ModuleCheckState.Ok, SSH, $"{pipe} is available")
      : new ModuleDoctorItem(ModuleCheckState.Warn, SSH,
        $"{pipe} was not found; with GnuPG, set enable-win32-openssh-support in gpg-agent.conf",
        (int)ErrorCode.SshAgentUnavailable);

  private static async Task<ModuleDoctorItem> ExtraSocketAsync(string? configured, CancellationToken ct) {
    try {
      var path = configured ?? await GpgExtraSocketConnector.ResolveExtraSocketPathAsync(ct).ConfigureAwait(false);
      if (File.Exists(path)) {
        return new ModuleDoctorItem(ModuleCheckState.Ok, GPG, path);
      }

      // A session starts gpg-agent only for the usual socket.
      return configured is null
        ? new ModuleDoctorItem(ModuleCheckState.Info, GPG, "gpg-agent is not running; it starts with the first use")
        : new ModuleDoctorItem(ModuleCheckState.Warn, GPG, $"{path} was not found",
          (int)ErrorCode.AgentSocketUnavailable);
    }
    catch (CodedException error) { return DoctorReport.Problem(ModuleCheckState.Warn, GPG, error); }
  }
}
