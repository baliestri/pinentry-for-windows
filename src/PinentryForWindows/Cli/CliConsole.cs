// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Reflection;
using Spectre.Console;

namespace PinentryForWindows.Cli;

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
    console.MarkupLine($"[bold #6D0561]{Markup.Escape(PRODUCT_TITLE)}[/] [dim]{Markup.Escape(subtitle)}[/]");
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

    console.MarkupLine("[bold #6D0561]Usage:[/] [darkorange]pfw[/] [yellow][[OPTIONS]][/] [yellow][[COMMAND]][/]");
    console.MarkupLine("       [darkorange]pfw[/]  [dim]Run in GnuPG Assuan pinentry mode (no arguments)[/]");
    console.WriteLine();

    WriteList(console, "Options:", [
      ("[darkorange]-h, --help[/]", "Print help"),
      ("[darkorange]-V, --version[/]", "Print version and license"),
      ("[darkorange]--no-color[/]", "Disable colored output (applies to any command)")
    ]);

    WriteList(console, "Commands:", [
      ("[darkorange]doctor[/]", "Check prerequisites, GnuPG, cache, and WSL2 bridge"),
      ("[darkorange]configure[/]", "Guided setup or teardown for Windows GnuPG and WSL2 bridge"),
      ("[darkorange]cache[/]", "Manage the Windows Hello-protected passphrase cache"),
      ("[darkorange]broker[/]", "Manage the Windows WSL2 broker and autostart"),
      ("[darkorange]client[/]", "Manage paired WSL2 client certificates and agent access")
    ]);

    console.MarkupLine("See '[darkorange]pfw <command> --help[/]' for more information on a specific command.");
  }

  public static bool WriteCommandHelp(string command, TextWriter? output = null) {
    var console = CreateConsole(output);
    switch (command) {
      case "doctor":
        console.MarkupLine("[bold #6D0561]Usage:[/] [darkorange]pfw doctor[/] [yellow][[OPTIONS]][/]");
        console.WriteLine();
        WriteList(console, "Options:", [
          ("[darkorange]--fix[/]", "Attempt to repair fixable issues"),
          ("[darkorange]-y, --yes[/]", "Confirm all prompts automatically")
        ]);
        return true;
      case "configure":
        console.MarkupLine("[bold #6D0561]Usage:[/] [darkorange]pfw configure[/] [yellow][[OPTIONS]][/]");
        console.WriteLine();
        WriteList(console, "Options:", [
          ("[darkorange]--gpg[/]", "Configure Windows gpg-agent.conf"),
          ("[darkorange]--bridge[/]", "Configure the WSL2 broker and optional pairing"),
          ("[darkorange]--print-only[/]", "Print the pinentry-program line without editing files"),
          ("[darkorange]--undo[/]", "Restore/remove gpg-agent.conf (with --clear-cache / --reset-broker)"),
          ("[darkorange]--distro[/] [yellow]<NAME>[/]", "WSL distribution name when pairing"),
          ("[darkorange]--relay-cert[/] [yellow]<PATH>[/]", "Path to the WSL relay client.cer"),
          ("[darkorange]--enable-gpg-agent[/]", "Approve and enable S.gpg-agent.extra forwarding"),
          ("[darkorange]--enable-ssh-agent[/]", "Approve and enable use of the Windows SSH keys"),
          ("[darkorange]--autostart[/]", "Enable HKCU sign-in autostart for the broker"),
          ("[darkorange]--start[/]", "Start the background broker immediately"),
          ("[darkorange]--no-restart-agent[/]", "Skip restarting gpg-agent"),
          ("[darkorange]-y, --yes[/]", "Confirm prompts automatically")
        ]);
        return true;
      case "cache":
        console.MarkupLine("[bold #6D0561]Usage:[/] [darkorange]pfw cache clear[/] [yellow][[<KEY|DIR>]][/]");
        console.WriteLine();
        WriteList(console, "Commands:", [
          ("[darkorange]clear[/] [yellow][[<KEY|DIR>]][/]",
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
      "[bold #6D0561]Usage:[/] [darkorange]pfw broker[/] [yellow]<SUBCOMMAND>[/] [yellow][[OPTIONS]][/]");
    console.WriteLine();
    WriteList(console, "Subcommands:", [
      ("[darkorange]init[/] [yellow][[<DIR>]][/]", "Create or load the Windows broker identity"),
      ("[darkorange]renew[/] [yellow][[<DIR>]][/]", "Renew the broker certificate while keeping paired clients"),
      ("[darkorange]reset[/] [yellow][[<DIR>]][/]", "Remove local broker identity and paired clients"),
      ("[darkorange]run[/] [yellow][[<DIR>]] [[OPTIONS]][/]", "Run the broker in the foreground"),
      ("[darkorange]start[/] [yellow][[<DIR>]] [[OPTIONS]][/]", "Start the broker hidden in the background"),
      ("[darkorange]stop[/] [yellow][[<DIR>]][/]", "Stop the background broker"),
      ("[darkorange]status[/] [yellow][[<DIR>]][/]", "Check if the background broker is running"),
      ("[darkorange]autostart enable[/] [yellow][[<DIR>]] [[OPTIONS]][/]", "Enable HKCU sign-in autostart"),
      ("[darkorange]autostart disable[/]", "Remove HKCU sign-in autostart"),
      ("[darkorange]vm-id[/] [yellow]<DISTRO>[/]", "Print the running WSL2 VM ID for a distribution")
    ]);
    WriteList(console, "Options for run, start and autostart enable:", [
      ("[darkorange]--enable-gpg-agent[/]", "Forward S.gpg-agent.extra to clients with approve-agent"),
      ("[darkorange]--gpg-extra-socket[/] [yellow]<PATH>[/]", "Override the S.gpg-agent.extra socket file"),
      ("[darkorange]--enable-ssh-agent[/]", "Let clients with approve-ssh use the Windows SSH keys"),
      ("[darkorange]--ssh-agent-pipe[/] [yellow]<NAME>[/]", "Override the SSH agent pipe (openssh-ssh-agent)")
    ]);
  }

  private static void WriteClientHelp(IAnsiConsole console) {
    console.MarkupLine(
      "[bold #6D0561]Usage:[/] [darkorange]pfw client[/] [yellow]<SUBCOMMAND>[/] [yellow][[OPTIONS]][/]");
    console.WriteLine();
    WriteList(console, "Subcommands:", [
      ("[darkorange]approve[/] [yellow]<CERT> <ORIGIN>[/]", "Pair a WSL2 client certificate (e.g. wsl:archlinux)"),
      ("[darkorange]replace[/] [yellow]<CERT> <ORIGIN>[/]",
        "Replace a renewed client certificate (drops agent and SSH approval)"),
      ("[darkorange]revoke[/] [yellow]<CERT>[/]", "Revoke a paired client certificate"),
      ("[darkorange]approve-agent[/] [yellow]<CERT>[/]", "Allow a paired client to reach Windows S.gpg-agent.extra"),
      ("[darkorange]revoke-agent[/] [yellow]<CERT>[/]", "Revoke S.gpg-agent.extra access while keeping pinentry"),
      ("[darkorange]approve-ssh[/] [yellow]<CERT>[/]", "Allow a paired client to use the Windows SSH keys"),
      ("[darkorange]revoke-ssh[/] [yellow]<CERT>[/]", "Revoke use of the Windows SSH keys while keeping pinentry")
    ]);
    WriteList(console, "Options:", [
      ("[darkorange]--broker-dir[/] [yellow]<DIR>[/]", "Override the default broker directory")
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
      $"[bold #6D0561]{Markup.Escape(PRODUCT_TITLE)}[/] [darkorange]{Markup.Escape(displayVersion)}[/] " +
      $"[dim]([/][yellow]{Markup.Escape(sha)}[/] [dim]{Markup.Escape(date)}, {Markup.Escape(LICENSE_TEXT)})[/]");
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
    console.MarkupLine($"[bold #6D0561]{Markup.Escape(heading)}[/]");
    var grid = new Grid();
    grid.AddColumn(new GridColumn { Padding = new Padding(2, 0, 3, 0), NoWrap = true });
    grid.AddColumn(new GridColumn { Padding = new Padding(0, 0, 0, 0) });

    foreach (var (left, right) in rows) grid.AddRow(new Markup(left), new Markup(Markup.Escape(right)));

    console.Write(grid);
    console.WriteLine();
  }
}
