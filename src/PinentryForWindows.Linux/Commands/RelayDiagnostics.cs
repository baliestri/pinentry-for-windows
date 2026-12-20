// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Cli.Terminal;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Linux.Relay;
using PinentryForWindows.Linux.Security;
using Spectre.Console;
using static PinentryForWindows.Cli.Terminal.CliTheme;

namespace PinentryForWindows.Linux.Commands;

[SupportedOSPlatform("linux")]
internal static class RelayDiagnostics {
  private readonly static UTF8Encoding _utf8NoBom = new(false);

  private readonly static string[] _legacyRelayFileNames =
    ["pfw-relay", "pfw-relay-linux-x86_64", "pfw-relay-linux-aarch64"];

  public static async Task<int> RunAsync(ProductInfo product, string relayDirectory, bool fix, bool assumeYes,
    CancellationToken ct) {
    var productVersion = product.DisplayVersion;
    var console = CliOutput.CreateConsole();
    CliOutput.WriteBanner(console, "DOCTOR / WSL2 relay diagnostics");

    var checks = await RunChecksWithStatusAsync(console, productVersion, relayDirectory, ct).ConfigureAwait(false);
    RenderReport(console, checks);

    var fixable = checks.Where(static c =>
      c.FixAsync is not null && c.Severity is DoctorSeverity.Warn or DoctorSeverity.Fail).ToArray();
    var applied = await MaybeApplyFixesAsync(console, fixable, fix, assumeYes, ct).ConfigureAwait(false);
    if (applied) {
      console.WriteLine();
      checks = await RunChecksWithStatusAsync(console, productVersion, relayDirectory, ct).ConfigureAwait(false);
      console.MarkupLine($"[{ACCENT}]AFTER FIXES[/]");
      console.WriteLine();
      RenderReport(console, checks);
    }

    return checks.Any(static c => c.Severity == DoctorSeverity.Fail) ? 1 : 0;
  }

  private static async Task<List<DoctorCheck>> RunChecksWithStatusAsync(IAnsiConsole console, string productVersion,
    string relayDirectory, CancellationToken ct) {
    if (!CliOutput.IsInteractive) {
      return await CollectChecksAsync(productVersion, relayDirectory, null, ct).ConfigureAwait(false);
    }

    List<DoctorCheck> checks = [];
    await console.Status()
      .Spinner(Spinner.Known.Dots)
      .SpinnerStyle(Style.Parse(ACCENT))
      .StartAsync("Checking environment...", async ctx =>
      {
        checks = await CollectChecksAsync(productVersion, relayDirectory, status => ctx.Status(status), ct)
          .ConfigureAwait(false);
      }).ConfigureAwait(false);
    return checks;
  }

  private static async Task<List<DoctorCheck>> CollectChecksAsync(string productVersion, string relayDirectory,
    Action<string>? reportStatus, CancellationToken ct) {
    var fullDir = Path.GetFullPath(relayDirectory);
    reportStatus?.Invoke("Checking environment...");
    var checks = new List<DoctorCheck> {
      new("ENVIRONMENT", "executable", DoctorSeverity.Ok,
        $"{productVersion} ({RelayExecutable.TryGetPath() ?? "unknown"})")
    };

    reportStatus?.Invoke("Checking relay identity and certificates...");
    AddIdentityChecks(checks, fullDir);
    reportStatus?.Invoke("Checking WSL GnuPG configuration...");
    await AddGnuPgCheckAsync(checks, fullDir, ct).ConfigureAwait(false);
    reportStatus?.Invoke("Checking for pfw-relay 2.x leftovers...");
    AddLegacyUnitCheck(checks, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    return checks;
  }

  private static void AddIdentityChecks(List<DoctorCheck> checks, string relayDir) {
    if (string.Equals(relayDir, "/mnt", StringComparison.Ordinal) ||
        relayDir.StartsWith("/mnt/", StringComparison.Ordinal)) {
      checks.Add(new DoctorCheck("RELAY IDENTITY", "directory", DoctorSeverity.Fail,
        "must live on the Linux filesystem, not under /mnt/", Code: ErrorCode.RelayPermissionsTooBroad));
      return;
    }

    var identity = new RelayIdentity(relayDir);
    if (!File.Exists(identity.PrivateKeyPath) ||
        !File.Exists(identity.PublicCertificatePath)) {
      checks.Add(new DoctorCheck("RELAY IDENTITY", "status", DoctorSeverity.Warn,
        $"not initialized in {relayDir}",
        "Initialize Linux relay identity (0700 dir, 0600 key)",
        _ =>
        {
          identity.Create();
          return Task.CompletedTask;
        }, ErrorCode.RelayIdentityMissing));
      return;
    }

    const UnixFileMode MASK = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
                              UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
    var keyModeOk = (File.GetUnixFileMode(identity.PrivateKeyPath) & MASK) == UnixFileMode.None;
    var dirModeOk = (File.GetUnixFileMode(relayDir) & MASK) == UnixFileMode.None;
    checks.Add(new DoctorCheck("RELAY IDENTITY", "permissions",
      keyModeOk && dirModeOk ? DoctorSeverity.Ok : DoctorSeverity.Fail,
      keyModeOk && dirModeOk
        ? "directory 0700, private key 0600"
        : "overly broad permissions",
      keyModeOk && dirModeOk ? null : "Restrict relay directory to 0700 and client.pfx to 0600",
      keyModeOk && dirModeOk
        ? null
        : _ =>
        {
          File.SetUnixFileMode(relayDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
          File.SetUnixFileMode(identity.PrivateKeyPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
          return Task.CompletedTask;
        },
      keyModeOk && dirModeOk ? null : ErrorCode.RelayPermissionsTooBroad));

    AddCertCheck(checks, "client certificate", identity.PublicCertificatePath, ErrorCode.RelayCertificateExpired,
      "Renew expired client certificate",
      _ =>
      {
        identity.Renew();
        return Task.CompletedTask;
      });

    var brokerCertPath = Path.Combine(relayDir, "broker.cer");
    if (File.Exists(brokerCertPath)) {
      AddCertCheck(checks, "pinned broker certificate", brokerCertPath, ErrorCode.PinnedBrokerExpired);
    }
    else {
      checks.Add(new DoctorCheck("RELAY IDENTITY", "pinned broker certificate", DoctorSeverity.Warn,
        "not pinned yet (run: pfw identity trust-broker <broker.cer>)", Code: ErrorCode.BrokerNotPinned));
    }
  }

  private static void AddCertCheck(List<DoctorCheck> checks, string name, string certPath, ErrorCode expiredCode,
    string? expiredFixDescription = null, Func<CancellationToken, Task>? expiredFix = null) {
    try {
      using var cert = X509CertificateLoader.LoadCertificateFromFile(certPath);
      var expiry = cert.NotAfter.ToUniversalTime();
      var now = DateTime.UtcNow;
      var date = expiry.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
      if (expiry <= now) {
        checks.Add(new DoctorCheck("RELAY IDENTITY", name, DoctorSeverity.Fail, $"expired on {date}",
          expiredFixDescription, expiredFix, expiredCode));
      }
      else if (expiry <= now.AddDays(30)) {
        checks.Add(new DoctorCheck("RELAY IDENTITY", name, DoctorSeverity.Warn, $"expires on {date}"));
      }
      else {
        checks.Add(new DoctorCheck("RELAY IDENTITY", name, DoctorSeverity.Ok, $"valid until {date}"));
      }
    }
    catch (Exception error) when (error is IOException or CryptographicException or UnauthorizedAccessException) {
      checks.Add(new DoctorCheck("RELAY IDENTITY", name, DoctorSeverity.Fail, "certificate file could not be read",
        Code: ErrorCode.CertificateUnreadable));
    }
  }

  private static async Task AddGnuPgCheckAsync(List<DoctorCheck> checks, string relayDir, CancellationToken ct) {
    var homeDir = await TryResolveGpgHomeAsync(ct).ConfigureAwait(false);
    if (homeDir is null) {
      checks.Add(new DoctorCheck("WSL GNUPG", "gpgconf", DoctorSeverity.Warn, "not found in PATH",
        Code: ErrorCode.GpgConfNotFound));
      return;
    }

    var configPath = Path.Combine(homeDir, "gpg-agent.conf");
    var executable = RelayExecutable.TryGetPath() ?? string.Empty;
    string? configured = null;
    var legacy = false;
    if (File.Exists(configPath)) {
      var content = await File.ReadAllTextAsync(configPath, ct).ConfigureAwait(false);
      legacy = PointsToLegacyRelay(content);
      var line = content.Split('\n').FirstOrDefault(static text =>
        text.TrimStart().StartsWith("pinentry-program ", StringComparison.OrdinalIgnoreCase));
      configured = line?.Trim().Split(' ', 2)[1].Trim();
    }

    if (legacy) {
      var canReplace = !string.IsNullOrWhiteSpace(executable);
      checks.Add(new DoctorCheck("WSL GNUPG", "gpg-agent.conf", DoctorSeverity.Warn,
        "gpg-agent still starts pfw-relay; run 'pfw configure --activate-pinentry'",
        canReplace ? "Point gpg-agent.conf at this pfw instead of pfw-relay" : null,
        canReplace ? token => ConfigureLinuxPinentryAsync(homeDir, executable, token) : null));
      return;
    }

    if (configured is not null &&
        string.Equals(configured, executable, StringComparison.Ordinal)) {
      checks.Add(new DoctorCheck("WSL GNUPG", "gpg-agent.conf", DoctorSeverity.Ok, "points to this pfw"));
      return;
    }

    var canFix = File.Exists(Path.Combine(relayDir, "broker.cer")) && !string.IsNullOrWhiteSpace(executable);
    var detail = configured is null
      ? "no pinentry-program configured"
      : $"points to {configured}";
    checks.Add(new DoctorCheck("WSL GNUPG", "gpg-agent.conf", DoctorSeverity.Info, detail,
      canFix ? "Configure WSL gpg-agent.conf to use this pfw" : null,
      canFix ? token => ConfigureLinuxPinentryAsync(homeDir, executable, token) : null));
  }

  /// <summary>
  ///   pfw-relay 2.x installed this unit for <c>pfw-relay agent</c>. The forwarding it ran moved to the tunnel module,
  ///   so the unit only starts a program that is gone; its removal is left to the user.
  /// </summary>
  private static void AddLegacyUnitCheck(List<DoctorCheck> checks, string home) {
    if (string.IsNullOrEmpty(home) ||
        !File.Exists(LegacyUnitPath(home))) {
      return;
    }

    checks.Add(new DoctorCheck("MIGRATION", "pfw-agent-relay.service", DoctorSeverity.Warn,
      "a gpg-agent and SSH relay unit from pfw-relay 2.x is still installed; install the tunnel module with " +
      "'pfw module install tunnel', or remove it with 'systemctl --user disable --now pfw-agent-relay.service'"));
  }

  internal static string LegacyUnitPath(string home)
    => Path.Combine(home, ".config", "systemd", "user", "pfw-agent-relay.service");

  /// <summary>
  ///   pfw-relay 2.x was installed as <c>pfw-relay</c> by Nix and as <c>pfw-relay-linux-&lt;arch&gt;</c> by the WSL
  ///   installer; a <c>pinentry-program</c> line naming either file is a leftover. Commented lines do not count.
  /// </summary>
  internal static bool PointsToLegacyRelay(string gpgAgentConf)
    => gpgAgentConf.Split('\n').Select(static line => line.Trim())
      .Where(static line => line.StartsWith("pinentry-program", StringComparison.Ordinal))
      .Select(static line => Path.GetFileName(line["pinentry-program".Length..].Trim()))
      .Any(static name => _legacyRelayFileNames.Contains(name, StringComparer.Ordinal));

  /// <summary>Asks <c>gpgconf --list-dirs homedir</c> for the GnuPG home in use.</summary>
  internal static async Task<string?> TryResolveGpgHomeAsync(CancellationToken ct) {
    var start = new ProcessStartInfo("gpgconf") {
      UseShellExecute = false,
      RedirectStandardOutput = true,
      RedirectStandardError = true
    };
    start.ArgumentList.Add("--list-dirs");
    start.ArgumentList.Add("homedir");
    try {
      using var process = Process.Start(start);
      if (process is null) {
        return null;
      }

      using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
      deadline.CancelAfter(TimeSpan.FromSeconds(5));
      var stdout = await process.StandardOutput.ReadToEndAsync(deadline.Token).ConfigureAwait(false);
      await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
      return process.ExitCode == 0 && !string.IsNullOrWhiteSpace(stdout) ? stdout.Trim() : null;
    }
    catch (Exception error) when (error is not OperationCanceledException || !ct.IsCancellationRequested) {
      return null;
    }
  }

  internal static async Task ConfigureLinuxPinentryAsync(string homeDir, string executablePath, CancellationToken ct) {
    Directory.CreateDirectory(homeDir);
    File.SetUnixFileMode(homeDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    var configPath = Path.Combine(homeDir, "gpg-agent.conf");
    var existing = File.Exists(configPath)
      ? await File.ReadAllLinesAsync(configPath, ct).ConfigureAwait(false)
      : [];

    if (File.Exists(configPath)) {
      var timestamp = DateTime.UtcNow.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture);
      File.Copy(configPath, $"{configPath}.pfw-backup.{timestamp}", true);
    }

    var updated = existing
      .Where(static line => !line.TrimStart().StartsWith("pinentry-program ", StringComparison.OrdinalIgnoreCase))
      .ToList();
    updated.Add($"pinentry-program {executablePath}");
    await File.WriteAllLinesAsync(configPath, updated, _utf8NoBom, ct).ConfigureAwait(false);
    File.SetUnixFileMode(configPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);

    await KillLinuxGpgAgentAsync(ct).ConfigureAwait(false);
  }

  internal static async Task KillLinuxGpgAgentAsync(CancellationToken ct) {
    var start = new ProcessStartInfo("gpgconf") {
      UseShellExecute = false,
      RedirectStandardOutput = true,
      RedirectStandardError = true
    };
    start.ArgumentList.Add("--kill");
    start.ArgumentList.Add("gpg-agent");
    try {
      using var process = Process.Start(start);
      if (process is not null) {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
      }
    }
    catch (Exception error) when (error is not OperationCanceledException || !ct.IsCancellationRequested) { }
  }

  private static async Task<bool> MaybeApplyFixesAsync(IAnsiConsole console, DoctorCheck[] fixable, bool fixFlag,
    bool assumeYes, CancellationToken ct) {
    if (fixable.Length == 0) {
      if (fixFlag) {
        console.MarkupLine("[green]✓ No fixable issues found.[/]");
      }

      return false;
    }

    if (!fixFlag &&
        !CliOutput.IsInteractive) {
      return false;
    }

    DoctorCheck[] selected;
    if (fixFlag && (assumeYes || !CliOutput.IsInteractive)) {
      selected = fixable;
    }
    else {
      console.WriteLine();
      if (!fixFlag &&
          !CliOutput.Confirm($"Found {fixable.Length} fixable issue(s). Select fixes to apply now?", false,
            false)) {
        return false;
      }

      selected = PromptFixSelection(fixable);
    }

    if (selected.Length == 0) {
      console.MarkupLine("[dim]No fixes selected.[/]");
      return false;
    }

    await ExecuteFixesAsync(console, selected, ct).ConfigureAwait(false);
    return true;
  }

  private static DoctorCheck[] PromptFixSelection(DoctorCheck[] fixable) {
    var prompt = new MultiSelectionPrompt<DoctorCheck>()
      .Title($"[{ACCENT}]Select fixes to apply:[/]")
      .NotRequired()
      .InstructionsText($"[dim](Press [{ACCENT}]<space>[/] to toggle, [green]<enter>[/] to confirm)[/]")
      .HighlightStyle(Style.Parse(ACCENT))
      .UseConverter(static item => $"{item.Name}: {item.FixDescription}");

    foreach (var item in fixable) {
      prompt.AddChoice(item);
      prompt.Select(item);
    }

    return [.. AnsiConsole.Prompt(prompt)];
  }

  private static async Task ExecuteFixesAsync(IAnsiConsole console, DoctorCheck[] selected, CancellationToken ct) {
    if (!CliOutput.IsInteractive) {
      foreach (var check in selected) {
        await check.FixAsync!(ct).ConfigureAwait(false);
        console.MarkupLine($"[green]✓ Fixed[/] [{COMMAND}]{Markup.Escape(check.Name)}[/]");
      }

      return;
    }

    await console.Status()
      .Spinner(Spinner.Known.Dots)
      .SpinnerStyle(Style.Parse(ACCENT))
      .StartAsync("Applying fixes...", async ctx =>
      {
        foreach (var check in selected) {
          ctx.Status($"Fixing {check.Name}...");
          await check.FixAsync!(ct).ConfigureAwait(false);
          console.MarkupLine($"[green]✓ Fixed[/] [{COMMAND}]{Markup.Escape(check.Name)}[/]");
        }
      }).ConfigureAwait(false);
  }

  private static void RenderReport(IAnsiConsole console, List<DoctorCheck> checks) {
    foreach (var group in checks.GroupBy(static c => c.Section, StringComparer.Ordinal)) {
      console.MarkupLine($"[{ACCENT}]{Markup.Escape(group.Key)}[/]");
      var grid = new Grid();
      grid.AddColumn(new GridColumn { Padding = new Padding(2, 0, 1, 0), NoWrap = true });
      grid.AddColumn(new GridColumn { Padding = new Padding(0, 0, 2, 0), NoWrap = true });
      grid.AddColumn(new GridColumn { Padding = new Padding(0, 0, 0, 0) });

      foreach (var check in group) {
        var (symbol, detailStyle) = check.Severity switch {
          DoctorSeverity.Ok => ("[green]✓[/]", "white"),
          DoctorSeverity.Warn => ("[yellow]![/]", "yellow"),
          DoctorSeverity.Fail => ("[red]✗[/]", "red"),
          var _ => ("[dim]·[/]", "dim")
        };
        var fixTag = check.FixAsync is not null && check.Severity is DoctorSeverity.Warn or DoctorSeverity.Fail
          ? " [dim](fixable)[/]"
          : string.Empty;
        var codeTag = check.Code is { } code ? $" [dim]{ErrorCatalog.CodeText(code)}[/]" : string.Empty;
        grid.AddRow(
          new Markup(symbol),
          new Markup($"[{COMMAND}]{Markup.Escape(check.Name)}[/]"),
          new Markup($"[{detailStyle}]{Markup.Escape(check.Details)}[/]{codeTag}{fixTag}"));
      }

      console.Write(grid);
      console.WriteLine();
    }

    if (checks.Any(static check => check.Code is not null)) {
      console.MarkupLine($"[dim]Look up PFW codes at {Markup.Escape(ErrorReporter.WIKI_URL)}[/]");
    }

    var failures = checks.Count(static c => c.Severity == DoctorSeverity.Fail);
    var warnings = checks.Count(static c => c.Severity == DoctorSeverity.Warn);
    if (failures > 0) {
      console.MarkupLine($"[red]✗ {failures} check(s) failed, {warnings} warning(s).[/]");
    }
    else if (warnings > 0) {
      console.MarkupLine($"[yellow]! {warnings} warning(s) found.[/]");
    }
    else {
      console.MarkupLine("[green]✓ All checks passed.[/]");
    }
  }

  private enum DoctorSeverity {
    Ok,
    Info,
    Warn,
    Fail
  }

  private sealed record DoctorCheck(
    string Section,
    string Name,
    DoctorSeverity Severity,
    string Details,
    string? FixDescription = null,
    Func<CancellationToken, Task>? FixAsync = null,
    ErrorCode? Code = null
  );
}
