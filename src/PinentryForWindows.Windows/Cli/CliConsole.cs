// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Reflection;
using Spectre.Console;
using static PinentryForWindows.Cli.CliTheme;

namespace PinentryForWindows.Windows.Cli;

internal static class CliConsole {
  private const string PRODUCT_TITLE = "Pinentry for Windows";
  private const string LICENSE_TEXT = "zlib/libpng License";

  private static bool _noColor = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR"));

  public static bool IsInteractive
    => !Console.IsInputRedirected && !Console.IsOutputRedirected && AnsiConsole.Profile.Capabilities.Interactive;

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

    if (hasNoColor || _noColor) {
      _noColor = true;
      AnsiConsole.Console = CreateConsole();
    }

    return remaining.ToArray();
  }

  public static IAnsiConsole CreateConsole(TextWriter? output = null) {
    var disableColor = output is not null || _noColor || Console.IsOutputRedirected;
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
    console.MarkupLine($"[{ACCENT}]{Markup.Escape(PRODUCT_TITLE)}[/] [dim]{Markup.Escape(subtitle)}[/]");
    console.WriteLine();
  }

  public static void WriteVersion(string productVersion, TextWriter? output = null) {
    var console = CreateConsole(output);
    WriteHeaderLine(console, productVersion);
  }

  public static void WriteHelp(string productVersion, TextWriter? output = null) {
    var console = CreateConsole(output);
    WriteHeaderLine(console, productVersion);
    console.MarkupLine("Native GnuPG pinentry for Windows and WSL2");
    console.WriteLine();

    console.MarkupLine($"[{ACCENT}]Usage:[/] [{COMMAND}]pfw[/] [{ARGUMENT}][[OPTIONS]][/] [{ARGUMENT}][[COMMAND]][/]");
    console.MarkupLine($"       [{COMMAND}]pfw[/]  [dim]Run in GnuPG Assuan pinentry mode (no arguments)[/]");
    console.WriteLine();

    WriteList(console, "Options:", [
      ($"[{COMMAND}]-h, --help[/]", "Print help"),
      ($"[{COMMAND}]-V, --version[/]", "Print version and license"),
      ($"[{COMMAND}]--no-color[/]", "Disable colored output (applies to any command)")
    ]);

    WriteList(console, "Commands:", [
      ($"[{COMMAND}]doctor[/]", "Check prerequisites, GnuPG, cache, and WSL2 bridge"),
      ($"[{COMMAND}]configure[/]", "Guided setup or teardown for Windows GnuPG and WSL2 bridge"),
      ($"[{COMMAND}]cache[/]", "Manage the Windows Hello-protected passphrase cache"),
      ($"[{COMMAND}]broker[/]", "Manage the Windows WSL2 broker and autostart"),
      ($"[{COMMAND}]client[/]", "Manage paired WSL2 client certificates and agent access")
    ]);

    console.MarkupLine($"See '[{COMMAND}]pfw <command> --help[/]' for more information on a specific command.");
  }

  public static bool WriteCommandHelp(string command, TextWriter? output = null) {
    var console = CreateConsole(output);
    switch (command) {
      case "doctor":
        console.MarkupLine($"[{ACCENT}]Usage:[/] [{COMMAND}]pfw doctor[/] [{ARGUMENT}][[OPTIONS]][/]");
        console.WriteLine();
        WriteList(console, "Options:", [
          ($"[{COMMAND}]--fix[/]", "Attempt to repair fixable issues"),
          ($"[{COMMAND}]-y, --yes[/]", "Confirm all prompts automatically")
        ]);
        return true;
      case "configure":
        console.MarkupLine($"[{ACCENT}]Usage:[/] [{COMMAND}]pfw configure[/] [{ARGUMENT}][[OPTIONS]][/]");
        console.WriteLine();
        WriteList(console, "Options:", [
          ($"[{COMMAND}]--gpg[/]", "Configure Windows gpg-agent.conf"),
          ($"[{COMMAND}]--bridge[/]", "Configure the WSL2 broker and optional pairing"),
          ($"[{COMMAND}]--print-only[/]", "Print the pinentry-program line without editing files"),
          ($"[{COMMAND}]--undo[/]", "Restore/remove gpg-agent.conf (with --clear-cache / --reset-broker)"),
          ($"[{COMMAND}]--distro[/] [{ARGUMENT}]<NAME>[/]", "WSL distribution name when pairing"),
          ($"[{COMMAND}]--relay-cert[/] [{ARGUMENT}]<PATH>[/]", "Path to the WSL relay client.cer"),
          ($"[{COMMAND}]--enable-gpg-agent[/]", "Approve and enable S.gpg-agent.extra forwarding"),
          ($"[{COMMAND}]--enable-ssh-agent[/]", "Approve and enable use of the Windows SSH keys"),
          ($"[{COMMAND}]--autostart[/]", "Enable HKCU sign-in autostart for the broker"),
          ($"[{COMMAND}]--start[/]", "Start the background broker immediately"),
          ($"[{COMMAND}]--no-restart-agent[/]", "Skip restarting gpg-agent"),
          ($"[{COMMAND}]-y, --yes[/]", "Confirm prompts automatically")
        ]);
        return true;
      case "cache":
        console.MarkupLine($"[{ACCENT}]Usage:[/] [{COMMAND}]pfw cache clear[/] [{ARGUMENT}][[<KEY|DIR>]][/]");
        console.WriteLine();
        WriteList(console, "Commands:", [
          ($"[{COMMAND}]clear[/] [{ARGUMENT}][[<KEY|DIR>]][/]",
            "Clear all entries, a local 40-hex keygrip, or an explicit data dir")
        ]);
        return true;
      case "broker":
        WriteBrokerHelp(console);
        return true;
      case "client":
        WriteClientHelp(console);
        return true;
      default:
        return false;
    }
  }

  private static void WriteBrokerHelp(IAnsiConsole console) {
    console.MarkupLine(
      $"[{ACCENT}]Usage:[/] [{COMMAND}]pfw broker[/] [{ARGUMENT}]<SUBCOMMAND>[/] [{ARGUMENT}][[OPTIONS]][/]");
    console.WriteLine();
    WriteList(console, "Subcommands:", [
      ($"[{COMMAND}]init[/] [{ARGUMENT}][[<DIR>]][/]", "Create or load the Windows broker identity"),
      ($"[{COMMAND}]renew[/] [{ARGUMENT}][[<DIR>]][/]", "Renew the broker certificate while keeping paired clients"),
      ($"[{COMMAND}]reset[/] [{ARGUMENT}][[<DIR>]][/]", "Remove local broker identity and paired clients"),
      ($"[{COMMAND}]run[/] [{ARGUMENT}][[<DIR>]] [[OPTIONS]][/]", "Run the broker in the foreground"),
      ($"[{COMMAND}]start[/] [{ARGUMENT}][[<DIR>]] [[OPTIONS]][/]", "Start the broker hidden in the background"),
      ($"[{COMMAND}]stop[/] [{ARGUMENT}][[<DIR>]][/]", "Stop the background broker"),
      ($"[{COMMAND}]status[/] [{ARGUMENT}][[<DIR>]][/]", "Check if the background broker is running"),
      ($"[{COMMAND}]autostart enable[/] [{ARGUMENT}][[<DIR>]] [[OPTIONS]][/]", "Enable HKCU sign-in autostart"),
      ($"[{COMMAND}]autostart disable[/]", "Remove HKCU sign-in autostart"),
      ($"[{COMMAND}]vm-id[/] [{ARGUMENT}]<DISTRO>[/]", "Print the running WSL2 VM ID for a distribution")
    ]);
    WriteList(console, "Options for run, start and autostart enable:", [
      ($"[{COMMAND}]--enable-gpg-agent[/]", "Forward S.gpg-agent.extra to clients with approve-agent"),
      ($"[{COMMAND}]--gpg-extra-socket[/] [{ARGUMENT}]<PATH>[/]", "Override the S.gpg-agent.extra socket file"),
      ($"[{COMMAND}]--enable-ssh-agent[/]", "Let clients with approve-ssh use the Windows SSH keys"),
      ($"[{COMMAND}]--ssh-agent-pipe[/] [{ARGUMENT}]<NAME>[/]", "Override the SSH agent pipe (openssh-ssh-agent)")
    ]);
  }

  private static void WriteClientHelp(IAnsiConsole console) {
    console.MarkupLine(
      $"[{ACCENT}]Usage:[/] [{COMMAND}]pfw client[/] [{ARGUMENT}]<SUBCOMMAND>[/] [{ARGUMENT}][[OPTIONS]][/]");
    console.WriteLine();
    WriteList(console, "Subcommands:", [
      ($"[{COMMAND}]approve[/] [{ARGUMENT}]<CERT> <ORIGIN>[/]", "Pair a WSL2 client certificate (e.g. wsl:archlinux)"),
      ($"[{COMMAND}]replace[/] [{ARGUMENT}]<CERT> <ORIGIN>[/]",
        "Replace a renewed client certificate (drops agent and SSH approval)"),
      ($"[{COMMAND}]revoke[/] [{ARGUMENT}]<CERT>[/]", "Revoke a paired client certificate"),
      ($"[{COMMAND}]approve-agent[/] [{ARGUMENT}]<CERT>[/]",
        "Allow a paired client to reach Windows S.gpg-agent.extra"),
      ($"[{COMMAND}]revoke-agent[/] [{ARGUMENT}]<CERT>[/]", "Revoke S.gpg-agent.extra access while keeping pinentry"),
      ($"[{COMMAND}]approve-ssh[/] [{ARGUMENT}]<CERT>[/]", "Allow a paired client to use the Windows SSH keys"),
      ($"[{COMMAND}]revoke-ssh[/] [{ARGUMENT}]<CERT>[/]", "Revoke use of the Windows SSH keys while keeping pinentry")
    ]);
    WriteList(console, "Options:", [
      ($"[{COMMAND}]--broker-dir[/] [{ARGUMENT}]<DIR>[/]", "Override the default broker directory")
    ]);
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

  private static void WriteHeaderLine(IAnsiConsole console, string productVersion) {
    var (sha, date) = GetBuildMetadata();
    var displayVersion = FormatDisplayVersion(productVersion);
    console.MarkupLine(
      $"[{ACCENT}]{Markup.Escape(PRODUCT_TITLE)}[/] [{COMMAND}]{Markup.Escape(displayVersion)}[/] " +
      $"[dim]([/][{ARGUMENT}]{Markup.Escape(sha)}[/] [dim]{Markup.Escape(date)}, {Markup.Escape(LICENSE_TEXT)})[/]");
  }

  private static string FormatDisplayVersion(string productVersion)
    => Version.TryParse(productVersion, out var parsed)
      ? $"v{parsed.Major}.{parsed.Minor}.{Math.Max(0, parsed.Build)}"
      : productVersion;

  private static (string Sha, string Date) GetBuildMetadata() {
    var sha = "0000000";
    var date = "unknown";
    foreach (var metadata in typeof(CliConsole).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
      if (string.Equals(metadata.Key, "CommitSha", StringComparison.Ordinal) &&
          !string.IsNullOrWhiteSpace(metadata.Value)) {
        sha = metadata.Value;
      }
      else if (string.Equals(metadata.Key, "CommitDate", StringComparison.Ordinal) &&
               !string.IsNullOrWhiteSpace(metadata.Value)) {
        date = metadata.Value;
      }

    return (sha, date);
  }

  private static void WriteList(IAnsiConsole console, string heading, (string Left, string Right)[] rows) {
    console.MarkupLine($"[{ACCENT}]{Markup.Escape(heading)}[/]");
    var grid = new Grid();
    grid.AddColumn(new GridColumn { Padding = new Padding(2, 0, 3, 0), NoWrap = true });
    grid.AddColumn(new GridColumn { Padding = new Padding(0, 0, 0, 0) });

    foreach (var (left, right) in rows) grid.AddRow(new Markup(left), new Markup(Markup.Escape(right)));

    console.Write(grid);
    console.WriteLine();
  }
}
