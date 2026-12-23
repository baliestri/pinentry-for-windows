// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using PinentryForWindows.Cli.Commands;
using Spectre.Console;
using static PinentryForWindows.Cli.Terminal.CliTheme;

namespace PinentryForWindows.Cli.Terminal;

/// <summary>Console setup, prompts and the shared layout of both command lines.</summary>
public static class CliOutput {
  public static bool IsInteractive
    => !Console.IsInputRedirected && !Console.IsOutputRedirected && AnsiConsole.Profile.Capabilities.Interactive;

  /// <summary>True after --no-color or with NO_COLOR set; modules receive it as PFW_COLOR=never.</summary>
  public static bool ColorDisabled { get; private set; } =
    !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR"));

  public static string[] StripGlobalOptions(string[] args) {
    var hasNoColor = false;
    var remaining = new List<string>(args.Length);
    foreach (var arg in args)
      if (string.Equals(arg, "--no-color", StringComparison.Ordinal)) {
        hasNoColor = true;
      }
      else {
        remaining.Add(arg);
      }

    if (hasNoColor || ColorDisabled) {
      ColorDisabled = true;
      AnsiConsole.Console = CreateConsole();
    }

    return remaining.ToArray();
  }

  public static IAnsiConsole CreateConsole(TextWriter? output = null) {
    var disableColor = output is not null || ColorDisabled || Console.IsOutputRedirected;
    var console = AnsiConsole.Create(new AnsiConsoleSettings {
      Ansi = disableColor ? AnsiSupport.No : AnsiSupport.Detect,
      ColorSystem = disableColor ? ColorSystemSupport.NoColors : ColorSystemSupport.Detect,
      Enrichment = new ProfileEnrichment { UseDefaultEnrichers = !disableColor },
      Out = new AnsiConsoleOutput(output ?? Console.Out)
    });
    if (disableColor) {
      console.Profile.Capabilities.Ansi = false;
      console.Profile.Capabilities.ColorSystem = ColorSystem.NoColors;
      console.Profile.Capabilities.Links = false;
    }

    return console;
  }

  public static void WriteBanner(IAnsiConsole console, string subtitle) {
    console.MarkupLine($"[{ACCENT}]{Markup.Escape(ProductInfo.TITLE)}[/] [dim]{Markup.Escape(subtitle)}[/]");
    console.WriteLine();
  }

  public static void WriteHeaderLine(IAnsiConsole console, ProductInfo product) {
    var plain =
      $"{ProductInfo.TITLE} {product.DisplayVersion} ({product.CommitSha} {product.CommitDate}, {ProductInfo.LICENSE})";
    // Scripts read the header as one line, and a development version is long enough to wrap at 80 columns.
    var width = console.Profile.Width;
    console.Profile.Width = Math.Max(width, plain.Length);
    try {
      console.MarkupLine(
        $"[{ACCENT}]{Markup.Escape(ProductInfo.TITLE)}[/] [{COMMAND}]{Markup.Escape(product.DisplayVersion)}[/] " +
        $"[dim]([/][{ARGUMENT}]{Markup.Escape(product.CommitSha)}[/] " +
        $"[dim]{Markup.Escape(product.CommitDate)}, {Markup.Escape(ProductInfo.LICENSE)})[/]");
    }
    finally {
      console.Profile.Width = width;
    }
  }

  public static void WriteList(IAnsiConsole console, string heading, IReadOnlyList<(string Left, string Right)> rows) {
    console.MarkupLine($"[{ACCENT}]{Markup.Escape(heading)}[/]");
    var grid = new Grid();
    grid.AddColumn(new GridColumn { Padding = new Padding(2, 0, 3, 0), NoWrap = true });
    grid.AddColumn(new GridColumn { Padding = new Padding(0, 0, 0, 0) });

    foreach (var (left, right) in rows) grid.AddRow(new Markup(left), new Markup(Markup.Escape(right)));

    console.Write(grid);
    console.WriteLine();
  }

  public static bool Confirm(string prompt, bool defaultValue, bool assumeYes) {
    if (assumeYes) {
      return true;
    }

    if (!IsInteractive) {
      return defaultValue;
    }

    return AnsiConsole.Prompt(new ConfirmationPrompt(prompt) { DefaultValue = defaultValue });
  }
}
