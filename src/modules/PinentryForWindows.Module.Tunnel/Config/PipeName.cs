// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Module.Tunnel.Config;

/// <summary>Names of local named pipes, as given to <c>pfw tunnel enable ssh --pipe</c>.</summary>
internal static class PipeName {
  public const string LOCAL_PREFIX = @"\\.\pipe\";

  /// <summary>Accepts a bare pipe name or its local <c>\\.\pipe\</c> form; pipes of other computers are refused.</summary>
  public static bool TryNormalize(string value, out string pipeName) {
    pipeName = value.StartsWith(LOCAL_PREFIX, StringComparison.OrdinalIgnoreCase)
      ? value[LOCAL_PREFIX.Length..]
      : value;
    return !string.IsNullOrWhiteSpace(pipeName) &&
           pipeName.AsSpan().IndexOfAny("\\/\":") < 0;
  }
}
