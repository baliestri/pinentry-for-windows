// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Module.Tunnel;

/// <summary>What the tunnel forwards: the restricted gpg-agent socket or the SSH agent.</summary>
internal enum TunnelTarget {
  Gpg,
  Ssh
}
