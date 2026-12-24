// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Text.RegularExpressions;
using PinentryForWindows.Cli.Terminal;
using Spectre.Console;

namespace PinentryForWindows.Cli.Tests;

/// <summary>Keeps fixed colors out of both command lines, so their output follows the terminal theme.</summary>
public sealed partial class CliThemeTests {
  private readonly static string _sourcePath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
    "..", "..", "..", "..", "..", "src"));

  private readonly static Color[] _themeColors = [
    Color.Default, Color.Black, Color.Maroon, Color.Green, Color.Olive, Color.Navy, Color.Purple, Color.Teal,
    Color.Silver, Color.Grey, Color.Red, Color.Lime, Color.Yellow, Color.Blue, Color.Fuchsia, Color.Aqua, Color.White
  ];

  // Markup tags such as [bold red], and styles or colors passed as a whole string.
  [GeneratedRegex("[\\[\"](?<style>[a-z][a-z0-9_ ]*|[a-z ]*#[0-9a-f]{3,6})[\\]\"]",
    RegexOptions.ExplicitCapture | RegexOptions.IgnoreCase, 1000)]
  private static partial Regex StyleText { get; }

  [Theory]
  [InlineData(CliTheme.ACCENT)]
  [InlineData(CliTheme.COMMAND)]
  [InlineData(CliTheme.ARGUMENT)]
  public void Named_styles_use_the_terminal_palette(string style) {
    Assert.NotEqual(Color.Default, Style.Parse(style).Foreground);
    Assert.True(FollowsTheme(style));
  }

  [Theory]
  [InlineData("bold #6D0561")]
  [InlineData("darkorange")]
  public void Fixed_colors_are_recognized(string style) {
    Assert.False(FollowsTheme(style));
    Assert.Equal(style, StyleText.Match($"[{style}]text[/]").Groups["style"].Value);
  }

  [Fact]
  public void Sources_have_no_fixed_colors() {
    var files = Directory.EnumerateFiles(_sourcePath, "*.cs", SearchOption.AllDirectories)
      .Where(static path => !path.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar,
        StringComparison.Ordinal)).ToArray();
    Assert.NotEmpty(files);
    Assert.All(files, static path => Assert.All(StyleText.Matches(File.ReadAllText(path)), match =>
    {
      var style = match.Groups["style"].Value;
      Assert.True(FollowsTheme(style), $"{Path.GetFileName(path)} uses the fixed color '{style}'");
    }));
  }

  // Text that is not a style has no color to check.
  private static bool FollowsTheme(string text)
    => !Style.TryParse(text, out var style) ||
       _themeColors.Contains(style.Foreground) && _themeColors.Contains(style.Background);
}
