// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Win32;
using PinentryForWindows.Cli.Commands;
using PinentryForWindows.Cli.Terminal;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Windows.Broker;
using PinentryForWindows.Windows.Cache;
using Spectre.Console;
using static PinentryForWindows.Cli.Terminal.CliTheme;

namespace PinentryForWindows.Windows.Commands;

internal static class PinentryDiagnostics {
  public static async Task<int> RunAsync(ProductInfo product, bool fix, bool assumeYes, CancellationToken ct) {
    var productVersion = product.DisplayVersion;
    var console = CliOutput.CreateConsole();
    CliOutput.WriteBanner(console, "DOCTOR / local & WSL2 bridge diagnostics");

    var checks = await RunChecksWithStatusAsync(console, productVersion, ct).ConfigureAwait(false);
    RenderReport(console, checks);

    var fixable = checks.Where(static c =>
      c.FixAsync is not null && c.Severity is DoctorSeverity.Warn or DoctorSeverity.Fail).ToArray();
    var applied = await MaybeApplyFixesAsync(console, fixable, fix, assumeYes, ct).ConfigureAwait(false);
    if (applied) {
      console.WriteLine();
      checks = await RunChecksWithStatusAsync(console, productVersion, ct).ConfigureAwait(false);
      console.MarkupLine($"[{ACCENT}]AFTER FIXES[/]");
      console.WriteLine();
      RenderReport(console, checks);
    }

    return checks.Any(static item => item.Severity == DoctorSeverity.Fail) ? 1 : 0;
  }

  private static async Task<List<DoctorCheck>> RunChecksWithStatusAsync(IAnsiConsole console, string productVersion,
    CancellationToken ct) {
    if (!CliOutput.IsInteractive) {
      return await CollectChecksAsync(productVersion, null, ct).ConfigureAwait(false);
    }

    List<DoctorCheck> checks = [];
    await console.Status()
      .Spinner(Spinner.Known.Dots)
      .SpinnerStyle(Style.Parse(ACCENT))
      .StartAsync("Checking environment...", async ctx =>
      {
        checks = await CollectChecksAsync(productVersion, status => ctx.Status(status), ct).ConfigureAwait(false);
      }).ConfigureAwait(false);
    return checks;
  }

  private static async Task<List<DoctorCheck>> CollectChecksAsync(string productVersion, Action<string>? reportStatus,
    CancellationToken ct) {
    reportStatus?.Invoke("Checking environment and Windows Hello...");
    var helloAvailable = new NativeWebAuthnPrf().IsAvailable;
    var checks = new List<DoctorCheck> {
      new("ENVIRONMENT", "executable", DoctorSeverity.Ok,
        $"{productVersion} ({Environment.ProcessPath ?? "unknown"})"),
      new("ENVIRONMENT", "windows hello (prf)", helloAvailable ? DoctorSeverity.Ok : DoctorSeverity.Warn,
        helloAvailable
          ? "platform authenticator available (PRF verified only when used)"
          : "platform authenticator unavailable; persistent cache disabled",
        Code: helloAvailable ? null : ErrorCode.HelloCacheUnavailable),
      new("ENVIRONMENT", "cache directory", DoctorSeverity.Ok, PinentryPaths.DataDirectory)
    };

    reportStatus?.Invoke("Checking Windows GnuPG configuration...");
    await AddGnuPgCheckAsync(checks, ct).ConfigureAwait(false);
    reportStatus?.Invoke("Checking WSL2 bridge and broker...");
    await AddBridgeChecksAsync(checks, ct).ConfigureAwait(false);
    return checks;
  }

  private static async Task AddGnuPgCheckAsync(List<DoctorCheck> checks, CancellationToken ct) {
    var homeDir = await GnuPgConfigManager.TryResolveHomeDirectoryAsync(ct).ConfigureAwait(false);
    if (homeDir is null) {
      checks.Add(new DoctorCheck("GNUPG", "gpgconf", DoctorSeverity.Warn,
        "not found in PATH — install GnuPG to configure pinentry", Code: ErrorCode.GpgConfNotFound));
      return;
    }

    var configured = await GnuPgConfigManager.ReadConfiguredPinentryAsync(homeDir, ct).ConfigureAwait(false);
    var executable = Environment.ProcessPath ?? string.Empty;
    if (configured is not null &&
        string.Equals(configured, executable, StringComparison.OrdinalIgnoreCase)) {
      checks.Add(new DoctorCheck("GNUPG", "gpg-agent.conf", DoctorSeverity.Ok, "points to this pinentry"));
      return;
    }

    var detail = configured is null
      ? "no pinentry-program configured"
      : $"points to {configured}";
    checks.Add(new DoctorCheck("GNUPG", "gpg-agent.conf", DoctorSeverity.Warn, detail,
      "Update Windows gpg-agent.conf to use this pfw executable",
      token => GnuPgConfigManager.ConfigurePinentryAsync(homeDir, executable, true, true, token)));
  }

  private static async Task AddBridgeChecksAsync(List<DoctorCheck> checks, CancellationToken ct) {
    var brokerDir = BrokerProcessManager.DefaultBrokerDirectory;
    var identity = new BrokerIdentity(brokerDir);
    DateTime? brokerExpiry;
    IReadOnlyList<PairedClient> clients;
    try {
      brokerExpiry = identity.ServerCertificateExpiry();
      clients = identity.Clients.List();
    }
    catch (Exception error) when (error is IOException or CryptographicException or UnauthorizedAccessException
                                    or CodedException) {
      checks.Add(new DoctorCheck("WSL2 BRIDGE", "certificates", DoctorSeverity.Fail, "could not be read",
        Code: ErrorCode.BrokerIdentityDamaged));
      return;
    }

    if (brokerExpiry is null) {
      checks.Add(new DoctorCheck("WSL2 BRIDGE", "status", DoctorSeverity.Info,
        "not configured (optional; run: pfw configure --bridge)"));
      return;
    }

    AddCertificateCheck(checks, "broker certificate", brokerExpiry.Value, ErrorCode.BrokerCertificateExpired,
      "Renew expired broker certificate",
      _ =>
      {
        identity.RenewServerCertificate();
        return Task.CompletedTask;
      });

    AddClientChecks(checks, clients);
    if (clients.Count > 0 &&
        await WslDistributions.ListAsync(ct).ConfigureAwait(false) is { } installed) {
      checks.AddRange(MissingDistributionChecks(clients, installed));
    }

    var hyperVRegistered = IsHyperVServiceRegistered();
    checks.Add(new DoctorCheck("WSL2 BRIDGE", "hyper-v service",
      hyperVRegistered ? DoctorSeverity.Ok : DoctorSeverity.Fail,
      hyperVRegistered
        ? "registered in HKLM"
        : "not registered — run elevated: reg add \"HKLM\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Virtualization\\GuestCommunicationServices\\" +
          HyperVEndpoint.ServiceId + "\" /v ElementName /t REG_SZ /d \"PinentryForWindows Broker\" /f",
      Code: hyperVRegistered ? null : ErrorCode.HyperVServiceNotRegistered));

    AddBrokerProcessAndAutostartChecks(checks, brokerDir);
    if (new BrokerErrorLog(brokerDir).ReadLast() is { } last) {
      checks.Add(new DoctorCheck("WSL2 BRIDGE", "last broker error", DoctorSeverity.Info,
        $"{last.TimeUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}: " +
        ErrorCatalog.Get(last.Code).Title, Code: last.Code));
    }
  }

  private static void AddClientChecks(List<DoctorCheck> checks, IReadOnlyList<PairedClient> clients) {
    foreach (var client in clients) {
      var grants = client.Grants.Count == 0 ? "none" : string.Join(", ", client.Grants);
      AddCertificateCheck(checks, $"client {client.Origin}", client.Expiry, ErrorCode.RelayCertificateExpired,
        detailSuffix: $"; grants: {grants}");
    }
  }

  /// <summary>Pairings whose <c>wsl:</c> distribution is no longer registered in WSL.</summary>
  internal static IEnumerable<DoctorCheck> MissingDistributionChecks(IReadOnlyList<PairedClient> clients,
    IReadOnlyList<string> installed) {
    foreach (var client in clients) {
      if (!client.Origin.StartsWith("wsl:", StringComparison.Ordinal)) {
        continue;
      }

      var name = client.Origin["wsl:".Length..];
      if (!installed.Contains(name, StringComparer.OrdinalIgnoreCase)) {
        yield return new DoctorCheck("WSL2 BRIDGE", $"client {client.Origin}", DoctorSeverity.Warn,
          $"distribution {name} is not installed; remove its pairing with: pfw client remove {client.Origin}");
      }
    }
  }

  private static void AddBrokerProcessAndAutostartChecks(List<DoctorCheck> checks, string brokerDir) {
    if (BrokerProcessManager.TryGetRunning(brokerDir, out var running)) {
      checks.Add(new DoctorCheck("WSL2 BRIDGE", "broker process", DoctorSeverity.Ok,
        $"running ({running})"));
    }
    else if (BrokerProcessManager.HasStalePidFile(brokerDir)) {
      checks.Add(new DoctorCheck("WSL2 BRIDGE", "broker process", DoctorSeverity.Warn,
        "stale broker.pid found",
        "Remove stale broker.pid",
        _ =>
        {
          BrokerProcessManager.DeletePidFile(brokerDir);
          return Task.CompletedTask;
        }));
    }
    else {
      checks.Add(new DoctorCheck("WSL2 BRIDGE", "broker process", DoctorSeverity.Info,
        "stopped (start with: pfw broker start)"));
    }

    checks.Add(AutostartCheck(BrokerProcessManager.GetAutostartCommand(), Environment.ProcessPath));
  }

  internal static DoctorCheck AutostartCheck(string? autostart, string? currentExecutable) {
    if (autostart is null) {
      return new DoctorCheck("WSL2 BRIDGE", "autostart", DoctorSeverity.Info, "not configured");
    }

    if (currentExecutable is not null &&
        BrokerProcessManager.LegacyAutostartDirectory(autostart, currentExecutable) is { } legacyDirectory) {
      return new DoctorCheck("WSL2 BRIDGE", "autostart", DoctorSeverity.Warn,
        "uses a command from before v2.2.0, so the broker does not start at sign-in; run pfw broker autostart enable",
        "Update HKCU broker autostart entry to the current command",
        _ =>
        {
          BrokerProcessManager.EnableAutostart(legacyDirectory);
          return Task.CompletedTask;
        }, ErrorCode.AutostartEntryInvalid);
    }

    var exePath = ExtractQuotedPrefix(autostart);
    var valid = exePath is not null && File.Exists(exePath);
    // Only this executable's entry is rewritten: another one may be a 2.x release that still forwards agents.
    if (valid &&
        currentExecutable is not null &&
        string.Equals(exePath, currentExecutable, StringComparison.OrdinalIgnoreCase) &&
        BrokerCommand.HasLegacyFlags(autostart)) {
      var directory = BrokerProcessManager.AutostartDirectory(autostart, currentExecutable) ??
                      BrokerProcessManager.DefaultBrokerDirectory;
      return new DoctorCheck("WSL2 BRIDGE", "autostart", DoctorSeverity.Warn,
        "the broker autostart entry still has forwarding options from 2.x",
        "Rewrite HKCU broker autostart entry without the forwarding options",
        _ =>
        {
          BrokerProcessManager.EnableAutostart(directory);
          return Task.CompletedTask;
        });
    }

    Func<CancellationToken, Task>? fixAutostart = valid
      ? null
      : static _ =>
      {
        BrokerProcessManager.DisableAutostart();
        return Task.CompletedTask;
      };
    return new DoctorCheck("WSL2 BRIDGE", "autostart", valid ? DoctorSeverity.Ok : DoctorSeverity.Warn,
      valid ? "configured in HKCU Run" : $"points to missing executable ({exePath})",
      valid ? null : "Disable broken HKCU broker autostart entry",
      fixAutostart, valid ? null : ErrorCode.AutostartEntryInvalid);
  }

  private static void AddCertificateCheck(List<DoctorCheck> checks, string name, DateTime expiry,
    ErrorCode expiredCode, string? expiredFixDescription = null, Func<CancellationToken, Task>? expiredFix = null,
    string detailSuffix = "") {
    var now = DateTime.UtcNow;
    var date = expiry.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    if (CertificateLifetime.IsExpired(expiry, now)) {
      checks.Add(new DoctorCheck("WSL2 BRIDGE", name, DoctorSeverity.Fail, $"expired on {date}{detailSuffix}",
        expiredFixDescription, expiredFix, expiredCode));
    }
    else if (CertificateLifetime.IsExpiringSoon(expiry, now)) {
      checks.Add(new DoctorCheck("WSL2 BRIDGE", name, DoctorSeverity.Warn, $"expires on {date}{detailSuffix}"));
    }
    else {
      checks.Add(new DoctorCheck("WSL2 BRIDGE", name, DoctorSeverity.Ok, $"valid until {date}{detailSuffix}"));
    }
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
          !CliOutput.Confirm($"Found {fixable.Length} fixable issue(s). Select fixes to apply now?", false, false)) {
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

  private static bool IsHyperVServiceRegistered() {
    using var key = Registry.LocalMachine.OpenSubKey(
      @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Virtualization\GuestCommunicationServices\" +
      HyperVEndpoint.ServiceId);
    return key is not null;
  }

  private static string? ExtractQuotedPrefix(string command) {
    if (!command.StartsWith('"')) {
      return null;
    }

    var end = command.IndexOf('"', 1);
    return end > 1 ? command[1..end] : null;
  }

  internal enum DoctorSeverity {
    Ok,
    Info,
    Warn,
    Fail
  }

  internal sealed record DoctorCheck(
    string Section,
    string Name,
    DoctorSeverity Severity,
    string Details,
    string? FixDescription = null,
    Func<CancellationToken, Task>? FixAsync = null,
    ErrorCode? Code = null);
}
