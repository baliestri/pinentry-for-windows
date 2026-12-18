// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

namespace PinentryForWindows.Cli.Terminal;

/// <summary>
///   Markup styles of both command lines. Only the 16 colors that the terminal theme defines are used, so the output
///   follows a light or dark theme without having to detect it.
/// </summary>
public static class CliTheme {
  /// <summary>Titles and highlights: the theme's bright magenta. The normal one is too dark in common palettes.</summary>
  public const string ACCENT = "bold fuchsia";

  /// <summary>Commands, options and names: the theme's cyan. Some themes use bright cyan as a gray.</summary>
  public const string COMMAND = "teal";

  /// <summary>Placeholders for values: the theme's bright yellow.</summary>
  public const string ARGUMENT = "yellow";
}
