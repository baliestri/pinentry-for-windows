// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Contracts;

/// <summary>
///   Version of everything that crosses a process boundary between pfw and a module: module.json, the dispatch
///   variables, the internal modes and the doctor report. An additive change (an optional field, a new capability)
///   keeps the number; removing something or changing its meaning increments <see cref="CURRENT" />. A module outside
///   <see cref="MINIMUM" />..<see cref="CURRENT" /> is neither installed nor started.
/// </summary>
public static class ContractVersion {
  public const int CURRENT = 1;
  public const int MINIMUM = 1;

  public static bool IsSupported(int version)
    => version is >= MINIMUM and <= CURRENT;
}
