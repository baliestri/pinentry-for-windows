// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Contracts.Modules;
using PinentryForWindows.Module.Tunnel.Config;

namespace PinentryForWindows.Module.Tunnel.Linux;

/// <summary>What only the Linux module does. The project imports this namespace or the Windows one.</summary>
internal static class PlatformHost {
  public static IEnumerable<ICliCommand> CreateCommands()
    => OperatingSystem.IsLinux() ? LinuxCommands.Create(TunnelConfigStore.Default, TunnelService.Default) : [];

  public static async Task<IReadOnlyList<ModuleDoctorItem>> CheckAsync(TunnelConfig config, CancellationToken ct)
    => OperatingSystem.IsLinux()
      ? await LinuxChecks.RunAsync(config, TunnelService.Default, ct).ConfigureAwait(false)
      : [];

  /// <summary>Runs a mode that pfw starts, or gives <see langword="null" /> when the arguments are for the CLI.</summary>
  public static Task<int?> TryRunInternalModeAsync(string[] args, CancellationToken ct)
    => Task.FromResult<int?>(null);
}
