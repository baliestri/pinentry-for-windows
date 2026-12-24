// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics.CodeAnalysis;

namespace PinentryForWindows.Cli.Commands;

/// <summary>Where a command comes from; help lists the groups in this order.</summary>
public enum CommandGroup {
  Core,
  Platform,

  [SuppressMessage("ReSharper", "UnusedMember.Global",
    Justification = "Reserved for commands contributed by optional modules, such as pfw-tunnel.")]
  Module
}
