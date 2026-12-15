// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Reflection;
using Spectre.Console;
using static PinentryForWindows.Cli.CliTheme;

namespace PinentryForWindows.Relay.Cli;

internal static class RelayCliConsole {
  private const string PRODUCT_TITLE = "Pinentry for Windows - Relay";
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
    console.MarkupLine("WSL2 relay for Pinentry for Windows");
    console.WriteLine();

    console.MarkupLine(
      $"[{ACCENT}]Usage:[/] [{COMMAND}]pfw-relay[/] [{ARGUMENT}][[OPTIONS]][/] [{ARGUMENT}][[COMMAND]][/]");
    console.MarkupLine(
      $"       [{COMMAND}]pfw-relay[/] [{ARGUMENT}][[--run <DIR>]][/]  [dim]Run in GnuPG Assuan pinentry mode[/]");
    console.WriteLine();

    WriteList(console, "Options:", [
      ($"[{COMMAND}]-h, --help[/]", "Print help"),
      ($"[{COMMAND}]-V, --version[/]", "Print version and license"),
      ($"[{COMMAND}]--no-color[/]", "Disable colored output (applies to any command)"),
      ($"[{COMMAND}]--run[/] [{ARGUMENT}]<DIR>[/]", "Serve Assuan pinentry using an explicit relay directory")
    ]);

    WriteList(console, "Commands:", [
      ($"[{COMMAND}]doctor[/]", "Check identity, permissions, GnuPG, and agent relay"),
      ($"[{COMMAND}]configure[/]", "Guided setup or teardown for WSL2 pinentry and agent relay"),
      ($"[{COMMAND}]identity[/]", "Manage the Linux TLS client identity and broker pin"),
      ($"[{COMMAND}]agent[/]", "Expose the Windows gpg-agent and SSH agent on 0600 Unix sockets")
    ]);

    console.MarkupLine($"See '[{COMMAND}]pfw-relay <command> --help[/]' for more information on a specific command.");
  }

  public static bool WriteCommandHelp(string command, TextWriter? output = null) {
    var console = CreateConsole(output);
    switch (command) {
      case "doctor":
        console.MarkupLine($"[{ACCENT}]Usage:[/] [{COMMAND}]pfw-relay doctor[/] [{ARGUMENT}][[OPTIONS]][/]");
        console.WriteLine();
        WriteList(console, "Options:", [
          ($"[{COMMAND}]--fix[/]", "Attempt to repair fixable issues"),
          ($"[{COMMAND}]-y, --yes[/]", "Confirm all prompts automatically"),
          ($"[{COMMAND}]--dir[/] [{ARGUMENT}]<DIR>[/]", "Override the default relay directory")
        ]);
        return true;
      case "configure":
        console.MarkupLine($"[{ACCENT}]Usage:[/] [{COMMAND}]pfw-relay configure[/] [{ARGUMENT}][[OPTIONS]][/]");
        console.WriteLine();
        WriteList(console, "Options:", [
          ($"[{COMMAND}]--dir[/] [{ARGUMENT}]<DIR>[/]", "Override the default relay directory"),
          ($"[{COMMAND}]--broker-cert[/] [{ARGUMENT}]<PATH>[/]",
            "Pin Windows broker.cer (--replace-broker to replace)"),
          ($"[{COMMAND}]--activate-pinentry[/]", "Configure WSL gpg-agent.conf pinentry-program"),
          ($"[{COMMAND}]--start-agent[/]", "Start the background S.gpg-agent.extra relay"),
          ($"[{COMMAND}]--agent-socket[/] [{ARGUMENT}]<PATH>[/]", "Override the agent Unix socket path"),
          ($"[{COMMAND}]--install-service[/]", "Install systemd --user pfw-agent-relay.service"),
          ($"[{COMMAND}]--ssh[/]", "Also expose the Windows SSH agent (with --start-agent or --install-service)"),
          ($"[{COMMAND}]--undo[/]", "Undo WSL configuration (add --revoked-on-windows to delete identity)"),
          ($"[{COMMAND}]-y, --yes[/]", "Confirm prompts automatically")
        ]);
        return true;
      case "identity":
        console.MarkupLine(
          $"[{ACCENT}]Usage:[/] [{COMMAND}]pfw-relay identity[/] [{ARGUMENT}]<SUBCOMMAND>[/] [{ARGUMENT}][[OPTIONS]][/]");
        console.WriteLine();
        WriteList(console, "Subcommands:", [
          ($"[{COMMAND}]init[/] [{ARGUMENT}][[<DIR>]][/]", "Create the Linux relay private key and client.cer"),
          ($"[{COMMAND}]renew[/] [{ARGUMENT}][[<DIR>]][/]", "Renew client key and certificate, keeping the broker pin"),
          ($"[{COMMAND}]trust-broker[/] [{ARGUMENT}]<CERT>[/] [{COMMAND}]--replace[/]",
            "Pin or replace Windows broker.cer (--dir <DIR>)"),
          ($"[{COMMAND}]remove[/] [{ARGUMENT}][[<DIR>]][/]", "Remove the local client identity and pinned broker")
        ]);
        return true;
      case "agent":
        WriteAgentHelp(console);
        return true;
      default:
        return false;
    }
  }

  private static void WriteAgentHelp(IAnsiConsole console) {
    console.MarkupLine(
      $"[{ACCENT}]Usage:[/] [{COMMAND}]pfw-relay agent[/] [{ARGUMENT}]<SUBCOMMAND>[/] [{ARGUMENT}][[OPTIONS]][/]");
    console.WriteLine();
    WriteList(console, "Subcommands:", [
      ($"[{COMMAND}]run[/] [{ARGUMENT}][[<SOCKET>]][/]",
        "Run the S.gpg-agent.extra Unix socket relay in the foreground"),
      ($"[{COMMAND}]start[/] [{ARGUMENT}][[<SOCKET>]][/]", "Start the agent socket relay in the background"),
      ($"[{COMMAND}]stop[/]", "Stop the background agent relay cleanly (SIGTERM)"),
      ($"[{COMMAND}]status[/]", "Check if the background agent relay is running"),
      ($"[{COMMAND}]service install[/] [{ARGUMENT}][[<SOCKET>]][/]",
        "Install systemd --user unit pfw-agent-relay.service"),
      ($"[{COMMAND}]service uninstall[/]", "Disable and remove pfw-agent-relay.service")
    ]);
    WriteList(console, "Options:", [
      ($"[{COMMAND}]--ssh[/]", "Also serve the Windows SSH agent on S.ssh-agent (run, start, service install)"),
      ($"[{COMMAND}]--dir[/] [{ARGUMENT}]<DIR>[/]", "Override the default relay directory")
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
    foreach (var metadata in typeof(RelayCliConsole).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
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
