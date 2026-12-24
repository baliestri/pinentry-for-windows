// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Contracts.Protocols;

namespace PinentryForWindows.Module.Tunnel;

internal static class TunnelTargets {
  public static bool TryParse(string value, out TunnelTarget target) {
    target = string.Equals(value, "ssh", StringComparison.Ordinal) ? TunnelTarget.Ssh : TunnelTarget.Gpg;
    return value is "gpg" or "ssh";
  }

  public static TunnelTarget? FromProtocol(string protocol)
    => protocol switch {
      KnownProtocols.GPG_AGENT_EXTRA => TunnelTarget.Gpg,
      KnownProtocols.SSH_AGENT => TunnelTarget.Ssh,
      var _ => null
    };

  extension(TunnelTarget target) {
    public string Name()
      => target is TunnelTarget.Ssh ? "ssh" : "gpg";

    public string Protocol()
      => target is TunnelTarget.Ssh ? KnownProtocols.SSH_AGENT : KnownProtocols.GPG_AGENT_EXTRA;
  }
}
