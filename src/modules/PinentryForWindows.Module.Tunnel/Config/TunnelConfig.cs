// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Module.Tunnel.Config;

/// <summary>
///   What <c>tunnel.json</c> holds. Nothing is forwarded until a target is enabled. <paramref name="GpgSocket" /> and
///   <paramref name="SshPipe" /> replace the usual Windows locations and are ignored on Linux.
/// </summary>
internal sealed record TunnelConfig(
  bool Gpg = false,
  bool Ssh = false,
  string? GpgSocket = null,
  string? SshPipe = null
) {
  public bool IsEnabled(TunnelTarget target)
    => target is TunnelTarget.Ssh ? Ssh : Gpg;

  public TunnelConfig With(TunnelTarget target, bool enabled)
    => target is TunnelTarget.Ssh ? this with { Ssh = enabled } : this with { Gpg = enabled };

  public IReadOnlyList<TunnelTarget> EnabledTargets()
    => Enum.GetValues<TunnelTarget>().Where(IsEnabled).ToArray();
}
