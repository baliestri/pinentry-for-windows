// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Contracts.Modules;
using PinentryForWindows.Module.Tunnel.Config;

namespace PinentryForWindows.Module.Tunnel.Windows;

/// <summary>What only the Windows module does. The project imports this namespace or the Linux one.</summary>
internal static class PlatformHost {
  public static IEnumerable<ICliCommand> CreateCommands()
    => WindowsCommands.Create(TunnelConfigStore.Default, ChildProcessGate.Start);

  public static Task<IReadOnlyList<ModuleDoctorItem>> CheckAsync(TunnelConfig config, CancellationToken ct)
    => WindowsChecks.RunAsync(config, ct);

  /// <summary>Runs a mode that pfw starts, or gives <see langword="null" /> when the arguments are for the CLI.</summary>
  public static async Task<int?> TryRunInternalModeAsync(string[] args, CancellationToken ct)
    => args is ["--pfw-session", var protocol, var _]
      ? await SessionHost.RunAsync(protocol, TunnelConfigStore.Default, ct).ConfigureAwait(false)
      : null;
}
