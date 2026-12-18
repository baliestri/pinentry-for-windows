// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Linux.Commands;

/// <summary>Where the relay keeps its identity, and the --dir option that overrides it.</summary>
internal static class RelayDirectory {
  public static string Default
    => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
      ".config", "PinentryForWindows", "relay");

  /// <summary>Removes <c>--dir &lt;DIR&gt;</c> from the arguments. Fails when the option has no value.</summary>
  public static bool TryExtract(string[] args, out string relayDirectory, out string[] positional) {
    relayDirectory = Default;
    var list = new List<string>(args.Length);
    for (var i = 0; i < args.Length; i++)
      if (string.Equals(args[i], "--dir", StringComparison.Ordinal)) {
        if (i + 1 >= args.Length ||
            string.IsNullOrWhiteSpace(args[i + 1])) {
          positional = [];
          return false;
        }

        relayDirectory = args[++i];
      }
      else {
        list.Add(args[i]);
      }

    positional = list.ToArray();
    return true;
  }
}
